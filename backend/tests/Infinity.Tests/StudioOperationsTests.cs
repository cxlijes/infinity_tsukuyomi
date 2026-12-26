using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Infinity.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Tests;

public class StudioOperationsTests : CalendarApiTest
{
    protected override void Configure(IWebHostBuilder builder)
    {
        base.Configure(builder);
        builder.UseSetting("Privacy:PhotoBasis", "photo-v1");
        builder.UseSetting("Privacy:PhotoDays", "10");
        builder.UseSetting("Calls:MaxAttempts", "2");
        builder.UseSetting("Intake:WarningMinutes", "15");
    }

    [Fact]
    public async Task FirstReplyBeforeNextShiftIsVisibleImmediatelyToDirector()
    {
        await Setup();
        for (var i = 0; i < 2; i++)
            await Success(director.PutAsJsonAsync(Calendar + "/days/" + Day(clock.Now.AddDays(i)),
                new { revision = 0, intervals = Array.Empty<int>() }));
        await Request();
        var summary = await Success(director.GetAsync(Staff + "/requests/summary"));
        Assert.Equal(1, Assert.Single(summary.EnumerateArray()).GetProperty("beforeNextShift").GetInt32());
        var item = Assert.Single((await Success(manager.GetAsync(Staff + "/requests"))).GetProperty("items").EnumerateArray());
        Assert.True(item.GetProperty("beforeNextShift").GetBoolean());
        Assert.Equal(clock.Now.AddDays(1), item.GetProperty("dueAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task WarningPrecedesDeadlineWithoutChangingIt()
    {
        await Setup();
        await Request();
        var due = await db.ContactTasks.Select(t => t.DueAt).SingleAsync();
        clock.Now = due.AddMinutes(-15);
        using var session = await SignedIn("manager");
        var queue = await Success(session.GetAsync(Staff + "/requests"));
        var item = Assert.Single(queue.GetProperty("items").EnumerateArray());
        Assert.True(item.GetProperty("dueSoon").GetBoolean());
        Assert.False(item.GetProperty("overdue").GetBoolean());
        Assert.Equal(due, item.GetProperty("dueAt").GetDateTimeOffset());
        clock.Now = due.AddSeconds(1);
        var detail = await Success(session.GetAsync(Path(item.GetProperty("requestId").GetInt64())));
        Assert.True(detail.GetProperty("overdue").GetBoolean());
        Assert.False(detail.GetProperty("dueSoon").GetBoolean());
    }

    [Fact]
    public async Task ContactRetentionRequiresPolicyAndKeepsOpenRequests()
    {
        await Setup();
        var closed = await Request();
        var open = await Request();
        await db.Requests.Where(r => r.Id == closed).ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.ClosedAt, clock.Now.AddDays(-30)).SetProperty(r => r.Status, "closed"));
        await db.RedactExpired(clock.Now, null, default);
        await db.RedactExpired(clock.Now, 31, default);
        Assert.False(await db.Requests.AnyAsync(r => r.RedactedAt != null));
        await db.RedactExpired(clock.Now, 30, default);
        await db.RedactExpired(clock.Now, 30, default);
        Assert.True(await db.Requests.AnyAsync(r => r.Id == closed && r.RedactedAt != null && r.Phone == "" && r.Version == 3));
        Assert.True(await db.CustomerContacts.AnyAsync(c => c.RequestId == closed && c.Phone == "" && c.EndedAt != null));
        Assert.True(await db.CustomerContacts.AnyAsync(c => c.RequestId == open && c.Phone == Phone && c.EndedAt == null));
    }

    [Fact]
    public async Task FinalDryingReleasesMasterButKeepsBayUntilCleanupEnds()
    {
        await Setup();
        var from = new DateTimeOffset(clock.Now.UtcDateTime.Date.AddDays(1).AddHours(9).AddMinutes(50), TimeSpan.Zero);
        await Success(Post(director, Calendar + "/shifts", new
        {
            masterId = master, bay = "P", startsAt = from, endsAt = from.AddMinutes(100), purpose = "work",
            durationMinutes = 80, setupMinutes = 10, cleanupMinutes = 10, stepMinutes = 15,
            stages = new WorkStage[] { new("work", 60, "P"), new("dry", 20, "P") }
        }));
        var shift = await db.Shifts.SingleAsync();
        var slot = Assert.Single(shift.Slots());
        var windows = shift.Use(slot.Start, slot.BusyFrom, slot.BusyUntil).ToArray();
        double Minutes(string kind) => windows.Where(w => w.Kind == kind).Sum(w => (w.Until - w.From).TotalMinutes);
        Assert.Equal(100, Minutes("bay"));
        Assert.Equal(80, Minutes("master"));
        var dry = from.AddMinutes(70);
        var other = new Allocation("bay", shift.Bay, dry, dry.AddMinutes(15));
        Assert.Contains(windows, other.Intersects);
        Assert.DoesNotContain(windows, (other with { Kind = "master", Resource = master.ToString() }).Intersects);
        Assert.DoesNotContain(windows, (other with { From = slot.BusyUntil, Until = slot.BusyUntil.AddMinutes(15) }).Intersects);
    }

    [Fact]
    public async Task TC32_OvernightStorageRequiresApprovedPlaceAndNextShift()
    {
        await Setup();
        var start = new DateTimeOffset(clock.Now.UtcDateTime.Date.AddDays(1).AddHours(20), TimeSpan.Zero);
        var resume = await Shift(start.AddHours(12), purpose: "work");
        var shift = new
        {
            masterId = master, purpose = "work", bay = "P1", startsAt = start, endsAt = start.AddHours(13),
            durationMinutes = 780, stepMinutes = 15, storageApproved = false, resumeShiftId = (Guid?)null,
            stages = new WorkStage[] { new("work", 50, "P1"), new("move", 10, "S1"),
                new("storage", 660, "S1"), new("move", 10, "P1"), new("work", 50, "P1") }
        };
        var path = Calendar + "/shifts";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(director, path, shift)).StatusCode);
        shift = shift with { storageApproved = true };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(director, path, shift)).StatusCode);
        await Success(Post(director, path, shift with { resumeShiftId = resume }));
        var saved = await db.Shifts.SingleAsync(s => s.ResumeShiftId == resume);
        var windows = saved.Use(start, start, start.AddHours(13)).ToArray();
        var night = start.AddHours(6);
        Assert.Equal("S1", Assert.Single(windows, w => w.From <= night && night < w.Until).Resource.ToUpperInvariant());
        Assert.Equal(2, windows.Count(w => w.Kind == "bay" && w.From == start.AddHours(12)));
    }

    [Fact]
    public async Task TC35_MoveRollsBackOnWriteFailureAndSameKeyCanRetry()
    {
        await Setup();
        var id = await Request();
        var start = clock.Now.AddDays(2);
        var shiftId = await Shift(start);
        var visitId = (await Success(Book(id, shiftId, start))).GetProperty("visitId").GetGuid();
        var hold = await Success(Post(manager, Path(id) + "/holds",
            new { version = 3, visitId, visitVersion = 1, shiftId, startsAt = start.AddMinutes(15) }));
        var change = new { version = 4, visitId, visitVersion = 1, holdId = hold.GetProperty("holdId").GetGuid(),
            phone = Phone, clientConfirmed = true };
        var key = Guid.NewGuid().ToString();
        Task<HttpResponseMessage> Move() => Post(manager, Path(id) + "/visits", change, key);
        await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "VisitReminders" ADD CONSTRAINT fail_move CHECK (NOT "Cancelled")""");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Move()).StatusCode);
        Assert.Equal(start, (await db.Plans.AsNoTracking().SingleAsync(p => p.Status == "confirmed")).StartsAt);
        Assert.Equal(2, await db.VisitReminders.CountAsync(r => !r.Cancelled));
        Assert.Equal(4, await db.Requests.Select(r => r.Version).SingleAsync());
        await db.Database.ExecuteSqlRawAsync("""ALTER TABLE "VisitReminders" DROP CONSTRAINT fail_move""");
        await Success(Move());
        await Success(Move());
        Assert.Equal(start.AddMinutes(15), (await db.Plans.SingleAsync(p => p.Status == "confirmed")).StartsAt);
        Assert.Equal(2, await db.VisitReminders.CountAsync(r => !r.Cancelled));
        Assert.Equal(5, await db.Requests.Select(r => r.Version).SingleAsync());
    }

    [Fact]
    public async Task ChangesReflectAssignmentAndRevokePreviousOwner()
    {
        await Setup();
        var id = await Request();
        var second = await Seed("second", StaffRole.Manager);
        using var other = await SignedIn("second");
        var first = await Success(manager.GetAsync(Staff + "/changes"));
        Assert.Equal((await db.Users.SingleAsync(u => u.UserName == "manager")).Id, first.GetProperty("employeeId").GetGuid());
        var cursor = first.GetProperty("cursor").GetString();
        Assert.Equal(id, first.GetProperty("changed")[0].GetInt64());
        var next = Staff + "/changes?cursor=" + cursor;
        var idle = await Success(manager.GetAsync(next));
        Assert.Empty(idle.GetProperty("changed").EnumerateArray());
        Assert.Equal(cursor, idle.GetProperty("cursor").GetString());
        var isolated = await Success(other.GetAsync(next));
        Assert.True(isolated.GetProperty("reset").GetBoolean());
        Assert.Empty(isolated.GetProperty("changed").EnumerateArray());
        await Success(Post(manager, Path(id) + "/transfer", new {version=2,managerId=second,reason="shift"}));
        var after = await Success(manager.GetAsync(next));
        Assert.Equal(id, after.GetProperty("removed")[0].GetInt64());
    }

    [Fact]
    public async Task PhotoRequiresAssignmentAndSeparateRevocablePermission()
    {
        await Setup();
        using var worker = await SignedIn("master");
        await Seed("other", StaffRole.Master);
        using var other = await SignedIn("other");
        var id = await Request();
        var time = clock.Now.AddHours(1);
        var visitId = (await Success(Book(id,await Shift(time),time))).GetProperty("visitId").GetGuid();
        var car = await Success(Post(manager,Path(id)+"/vehicles",new {version=3,model="A4",authorityConfirmed=true}));
        clock.Now=time;
        await Success(Post(worker,Path(id)+"/visits/facts",new {version=4,visitId,visitVersion=1,fact="arrival",confirmed=true}));
        await Success(Post(worker,Path(id)+"/visits/start",new {version=5,visitId,visitVersion=2,
            vehicleId=car.GetProperty("vehicleId").GetGuid(),vehicleVersion=1,vehicleChecked=true,authorityChecked=true,safe=true}));
        var planId=(await db.Plans.SingleAsync()).Id;
        var photos=Staff+"/photos";
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"{photos}/upload/{planId}");
        var key=Guid.NewGuid();
        upload.Headers.Add("Idempotency-Key",key.ToString());
        upload.Headers.Add("X-Photo-Basis","photo-v1");
        upload.Headers.Add("X-Photo-Purpose","inspection");
        upload.Content = new ByteArrayContent(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        upload.Content.Headers.ContentType = new("image/png");
        await Success(worker.SendAsync(upload));
        var read=$"{photos}/{key}/read";
        Assert.Equal(HttpStatusCode.NotFound,(await other.PostAsJsonAsync(read,new {})).StatusCode);
        (await manager.PostAsJsonAsync(read,new {})).EnsureSuccessStatusCode();
        var permission=new {channel="website",until=clock.Now.AddDays(1),evidence="doc-1",authorized=true,deidentified=true};
        var grants=$"{photos}/{key}/permissions";
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(director,grants,permission with {authorized=false})).StatusCode);
        var grant=(await Success(Post(director,grants,permission))).GetProperty("id").GetGuid();
        var list = $"{photos}/list/{planId}";
        var review = new { reason = "quality_review" };
        var visible = await Success(Post(director, list, review));
        Assert.Equal(grant, visible[0].GetProperty("grants")[0].GetProperty("id").GetGuid());
        Assert.False((await Success(Post(manager, list, new { })))[0].TryGetProperty("grants", out _));
        var path=$"{photos}/permissions/{grant}";
        Assert.Equal(HttpStatusCode.NotFound,(await Post(director,path+"/publication/social",new {})).StatusCode);
        (await Post(director,path+"/publication/website",new {})).EnsureSuccessStatusCode();
        await Success(Post(director,path+"/revoke",new {}));
        Assert.Empty((await Success(Post(director, list, review)))[0].GetProperty("grants").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound,(await Post(director,path+"/publication/website",new {})).StatusCode);
        await Success(Post(director,Path(id)+"/privacy",new {version=6,reason="withdrawn",confirmed=true}));
        Assert.False(await db.Photos.AnyAsync());
        Assert.Equal(HttpStatusCode.NotFound,(await manager.GetAsync(Path(id)+"/contact")).StatusCode);
    }

    [Fact]
    public async Task DeliveryNeedsReconciliationBeforeRetry()
    {
        await Setup();
        var time=clock.Now.AddHours(2);
        await Success(Book(await Request(),await Shift(time),time));
        var calls=await Success(manager.GetAsync(Staff+"/deliveries"));
        var item=Assert.Single(calls.EnumerateArray());
        var path=Staff+"/deliveries/"+item.GetProperty("id").GetGuid();
        var first=await Success(Post(manager,path,new {version=1,action="begin",contactChecked=true}));
        var attemptId=first.GetProperty("attemptId").GetGuid();
        await Success(Post(manager,path,new {version=2,action="unknown",attemptId}));
        var uncertain = Assert.Single((await Success(manager.GetAsync(Staff+"/deliveries"))).EnumerateArray());
        Assert.True(uncertain.GetProperty("needsReconciliation").GetBoolean());
        Assert.True(uncertain.GetProperty("canRetry").GetBoolean());
        var retry=new {version=3,action="retry",attemptId,retryAt=clock.Now.AddMinutes(10),reconciled=false};
        Assert.Equal(HttpStatusCode.Conflict,(await Post(manager,path,retry)).StatusCode);
        await Success(Post(manager,path,retry with {reconciled=true}));
        var planned = Assert.Single((await Success(manager.GetAsync(Staff+"/deliveries"))).EnumerateArray());
        Assert.False(planned.GetProperty("due").GetBoolean());
        clock.Now=clock.Now.AddMinutes(10);
        var second=await Success(Post(manager,path,new {version=4,action="begin",contactChecked=true}));
        await Success(Post(manager,path,new {version=5,action="delivered",attemptId=second.GetProperty("attemptId").GetGuid()}));
        Assert.Empty((await Success(manager.GetAsync(Staff+"/deliveries"))).EnumerateArray());
        Assert.Equal(2,await db.Attempts.CountAsync());
    }

    [Fact]
    public async Task DayPolicyAndShiftReplacementProtectBookings()
    {
        await Setup();
        var time=clock.Now.AddDays(2);
        var shift=await Shift(time);
        await Success(Book(await Request(),shift,time));
        var path=Calendar+"/days/"+Day(time);
        var day=new { revision=0, intervals=Array.Empty<int>(),preview=true };
        var impact=await Success(director.PutAsJsonAsync(path,day));
        Assert.Single(impact.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(HttpStatusCode.Conflict,(await director.PutAsJsonAsync(path,day with {preview=false})).StatusCode);
        var change=new {masterId=master,bay="P2",startsAt=time,endsAt=time.AddHours(3),durationMinutes=30,
            stepMinutes=15,replacesShiftId=shift};
        Assert.Equal(HttpStatusCode.Conflict,(await Post(director,Calendar+"/shifts",change)).StatusCode);
        var future=Calendar+"/days/"+Day(time.AddDays(2));
        await Success(director.PutAsJsonAsync(future,day with {preview=false}));
        Assert.Equal(HttpStatusCode.Conflict,(await director.PutAsJsonAsync(future,day with {preview=false})).StatusCode);
    }

    [Fact]
    public async Task DuplicateCorrectionCreatesOneNewTaskAndNeverCopiesVisits()
    {
        await Setup();
        var original=await Request();
        var duplicate=await Request();
        var candidates=await Success(Post(manager,Staff+"/customers/candidates",new {phone=Phone}));
        Assert.Equal(2,candidates.GetArrayLength());
        await Success(Post(director,Path(duplicate)+"/close",
            new {version=2,outcome="duplicate",duplicateOfId=original,confirmed=true}));
        var input=new {version=3,reason="wrong_duplicate",consentConfirmed=true,identityConfirmed=true};
        var one=await Success(Post(director,Path(duplicate)+"/restore",input));
        var two=await Success(Post(director,Path(duplicate)+"/restore",input));
        Assert.Equal(one.GetRawText(),two.GetRawText());
        var fresh=one.GetProperty("requestId").GetInt64();
        Assert.True(await db.ContactTasks.AnyAsync(t=>t.RequestId==fresh && t.Status=="open"));
        Assert.False(await db.Plans.AnyAsync(p=>p.RequestId==fresh));
    }

    [Fact]
    public async Task ServiceRuleHidesNewSelectionOnlyFromEffectiveTime()
    {
        await Setup();
        var change=new {revision=0,mode="hidden",effectiveAt=clock.Now.AddHours(1)};
        await Success(director.PutAsJsonAsync(Staff+"/services/ppf/policy",change));
        Assert.Contains("ppf",await client.GetStringAsync("/api/v1/catalog"));
        clock.Now=clock.Now.AddHours(1);
        Assert.DoesNotContain("ppf",await client.GetStringAsync("/api/v1/catalog"));
    }
}

public class CallWindowTests : CalendarApiTest
{
    protected override void Configure(IWebHostBuilder builder)
    {
        base.Configure(builder);
        builder.UseSetting("Calls:Opens", "09:00");
        builder.UseSetting("Calls:Closes", "18:00");
    }

    [Fact]
    public async Task OutOfHoursReminderRequiresAgreementAndAllowedTime()
    {
        await Setup();
        var id = await Request();
        var time = new DateTimeOffset(clock.Now.UtcDateTime.Date.AddDays(2).AddHours(10), TimeSpan.Zero);
        await Success(Book(id, await Shift(time), time));
        var tasks = await Success(manager.GetAsync(Calendar + "/tasks"));
        var early = Assert.Single(tasks.GetProperty("arrange").EnumerateArray());
        var planId = early.GetProperty("planId").GetGuid();
        Assert.Equal(3, early.GetProperty("hoursBefore").GetInt32());
        var path = Path(id) + "/visits/reminders/plan";
        var plan = new { version = 3, planId, hoursBefore = 3, clientAgreed = false, agreedAt = time.AddHours(-1) };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(manager, path, plan)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(manager, path,
            plan with { clientAgreed = true, agreedAt = time.AddHours(-2) })).StatusCode);
        await Success(Post(manager, path, plan with { clientAgreed = true }));
        clock.Now = plan.agreedAt;
        using var session = await SignedIn("manager");
        var due = await Success(session.GetAsync(Calendar + "/tasks"));
        Assert.Equal(3, Assert.Single(due.GetProperty("calls").EnumerateArray()).GetProperty("hoursBefore").GetInt32());
        Assert.True(await db.VisitReminders.AnyAsync(r => r.HoursBefore == 24 && r.Outcome == "missed"));
    }
}
