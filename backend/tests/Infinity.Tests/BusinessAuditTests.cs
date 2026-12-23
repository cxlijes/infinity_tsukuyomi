using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Infinity.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Infinity.Tests;

public class BusinessAuditTests : CalendarApiTest
{
    private long id;
    private Guid vehicleId, visitId, reportId;
    private HttpClient technician = null!;
    private string Root => Path(id);

    protected override void Configure(IWebHostBuilder builder)
    {
        base.Configure(builder);
        builder.UseSetting("Quotes:Currency", "RUB");
        builder.UseSetting("Quotes:MaxTotal", "50000");
    }

    private async Task<Guid> Approved(bool staged = false)
    {
        await Setup();
        technician = await SignedIn("master");
        id = await Request();
        var start = clock.Now.AddHours(1);
        var visit = await Success(Book(id, await Shift(start), start));
        var inspectionVisit = visit.GetProperty("visitId").GetGuid();
        var car = await Success(Post(manager, Root + "/vehicles",
            new { version = 3, model = "A4", authorityConfirmed = true }));
        vehicleId = car.GetProperty("vehicleId").GetGuid();
        clock.Now = start;
        await Success(Post(technician, Root + "/visits/facts",
            new { version = 4, visitId = inspectionVisit, visitVersion = 1, fact = "arrival", confirmed = true }));
        await Success(Post(technician, Root + "/visits/start", new { version=5, visitId=inspectionVisit, visitVersion=2,
            vehicleId, vehicleVersion=1, vehicleChecked=true, authorityChecked=true, safe=true }));
        clock.Now = clock.Now.AddMinutes(25);
        var report = await Success(Post(technician, Root + "/inspections", new { version=6,
            visitId=inspectionVisit, visitVersion=3, findings="Сколы", recommendation="Полировка", feasible=true }));
        reportId = report.GetProperty("reportId").GetGuid();
        await Success(Post(technician, Root + "/visits/facts", new { version=7, visitId=inspectionVisit, visitVersion=4,
            fact="released", confirmed=true, recipientChecked=true }));
        await Offer(8, null);
        await Decide(9,1,"accept");
        var time = clock.Now.AddHours(1);
        var shift = staged ? (await Success(Post(director, Calendar + "/shifts", new
        {
            masterId = master, bay = "P1", startsAt = time, endsAt = time.AddHours(1), purpose = "work",
            durationMinutes = 30, stepMinutes = 15,
            stages = new WorkStage[] { new("work", 10, "P1"), new("dry", 10, "P1"), new("work", 10, "P1") }
        }))).GetProperty("shiftId").GetGuid() : await Shift(time, purpose:"work");
        var booking = await Success(Post(manager, Root+"/visits",new {version=10, shiftId=shift, startsAt=time,
            phone=Phone,clientConfirmed=true, resourcesChecked=true,quoteNumber=1}));
        visitId = booking.GetProperty("visitId").GetGuid();
        return inspectionVisit;
    }

    private Task<JsonElement> Offer(int version, int? baseNumber) => Success(Post(manager,Root+"/quotes",
        new {version,reportId,baseNumber,changes=baseNumber==null ? null : "Добавить объём",applicability="Капот",
        currency="RUB",lines=new[]{new {work="Полировка",materials="Паста",quantity=baseNumber==null?1:2,unitPrice=100}},
        durationMinutes=30,finishBy=clock.Now.AddDays(2),validUntil=clock.Now.AddHours(1)}));

    private Task<JsonElement> Decide(int version,int number,string decision) => Success(Post(manager,Root+"/quotes/decisions",
        new {version,number,decision,channel="phone",identityConfirmed=true,termsConfirmed=true,evidence="call-12",
        applicabilityChecked=true,planConfirmed=true}));

    private async Task<HttpResponseMessage> BeginWork(int version)
    {
        clock.Now = clock.Now.AddHours(1);
        await Success(Post(technician,Root+"/visits/facts",
            new {version,visitId,visitVersion=1,fact="arrival",confirmed=true}));
        return await Post(technician,Root+"/visits/start",new {version=version+1,visitId,visitVersion=2,
            vehicleId,vehicleVersion=1,vehicleChecked=true,authorityChecked=true,safe=true,quoteNumber=1,materialsReady=true});
    }

    [Fact]
    public async Task TC32_DryingOnlyReleasesMasterAfterConfirmation()
    {
        await Approved(staged: true);
        await Success(BeginWork(11));
        var stage = new { version = 13, visitId, visitVersion = 3, stageIndex = 1, confirmed = true };
        var path = Root + "/visits/stage";
        Assert.Equal(HttpStatusCode.Conflict, (await Post(technician, path, stage)).StatusCode);
        clock.Now = clock.Now.AddMinutes(10);
        async Task<Allocation[]> Current()
        {
            var plan = await db.Plans.AsNoTracking().Include(p => p.Shift).SingleAsync(p => p.VisitId == visitId);
            return plan.Use(clock.Now).Where(a => a.From <= clock.Now && clock.Now < a.Until).ToArray();
        }
        Assert.Contains(await Current(), a => a.Kind == "master");
        await Success(Post(technician, path, stage));
        Assert.DoesNotContain(await Current(), a => a.Kind == "master");
        Assert.Contains(await Current(), a => a.Kind == "bay");
        clock.Now = clock.Now.AddMinutes(10);
        await Success(Post(technician, path, stage with { version = 14, visitVersion = 4, stageIndex = 2 }));
        Assert.Contains(await Current(), a => a.Kind == "master");
    }

    [Fact]
    public async Task TC31_DeclinedExtraScopeShouldPreserveFeasibleBase()
    {
        var inspectionVisit = await Approved();
        var update=await Success(Post(technician,Root+"/inspections",new {version=11,visitId=inspectionVisit,visitVersion=5,
            findings="Базовый объём выполним",recommendation="Возможно дополнение",feasible=true,
            corrects=reportId,reason="Дополнительный осмотр",preservesQuoteNumber=1}));
        reportId=update.GetProperty("reportId").GetGuid();
        await Offer(12,1);
        await Decide(13,2,"decline");
        Assert.True(await db.Quotes.AnyAsync(q=>q.Number==1 && q.Status=="accepted"));
        var result=await BeginWork(14);
        Assert.True(result.IsSuccessStatusCode,$"TC31 old scope blocked: {result.StatusCode} {await result.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task TC18b_RecipientNotVerifiedShouldCreateManagerCheck()
    {
        await Approved();
        await Success(BeginWork(11));
        clock.Now=clock.Now.AddMinutes(25);
        await Success(Post(technician,Root+"/visits/control",new {version=13,visitId,visitVersion=3,quoteNumber=1,
            passed=true,result="Готово"}));
        var stop=await Post(technician,Root+"/visits/facts",new {version=14,visitId,visitVersion=4,fact="released",
            confirmed=true,recipientChecked=false});
        Assert.Equal(HttpStatusCode.UnprocessableEntity,stop.StatusCode);
        var tasks=await manager.GetStringAsync(Calendar+"/tasks");
        Assert.True(tasks.Contains(visitId.ToString()), $"TC18b release refused but manager sees {tasks}");
    }

    [Fact]
    public async Task BR16_OverrunShouldFlagNextReservation()
    {
        await Setup();
        var time=clock.Now.AddHours(1);
        var shift=await Shift(time);
        id=await Request();
        var other=await Request();
        visitId=(await Success(Book(id,shift,time))).GetProperty("visitId").GetGuid();
        var next=(await Success(Book(other,shift,time.AddMinutes(30)))).GetProperty("visitId").GetGuid();
        clock.Now=time;
        using var masterClient=await SignedIn("master");
        await Success(Post(masterClient,Root+"/visits/facts",new {version=3,visitVersion=1,visitId,fact="arrival",confirmed=true}));
        clock.Now=time.AddMinutes(31);
        var tasks=await manager.GetStringAsync(Calendar+"/tasks");
        Assert.Contains(next.ToString(), tasks);
        Assert.Contains(visitId.ToString(), tasks);
        Assert.True((await db.Plans.SingleAsync(p=>p.VisitId==next)).AtRisk);
        await manager.GetStringAsync(Calendar + "/tasks");
        Assert.Equal(2, await db.Deliveries.CountAsync(d => d.Topic == "overrun" && d.Status == "pending"));
    }

    [Fact]
    public async Task TC21a_ReplayAfterCancellationNeedsCurrentApplicability()
    {
        await Setup();
        id=await Request();
        var time=clock.Now.AddHours(1);
        var shift=await Shift(time);
        var first=await Success(Book(id,shift,time,"one"));
        visitId=first.GetProperty("visitId").GetGuid();
        await Success(Post(manager,Root+"/visits/cancel",new {version=3,visitId,visitVersion=1,
            confirmed=true,reason="client_request"}));
        Assert.True(await db.Plans.AnyAsync(p=>p.VisitId==visitId && p.Status=="cancelled"));
        var replay=await Success(Book(id,shift,time,"one"));
        Assert.False(replay.GetProperty("current").GetBoolean());
        Assert.Equal(4,replay.GetProperty("currentVersion").GetInt32());
        Assert.Equal(first.GetRawText(),replay.GetProperty("original").GetRawText());
    }

    [Fact]
    public async Task BR08_DisabledManagerMustNotKeepOpenTasksUnattended()
    {
        await Setup();
        id=await Request();
        var user=(await db.Requests.SingleAsync()).AssignedManagerId;
        var response=await director.PutAsJsonAsync($"{Employees}/{user}/access",
            new {role="Manager",groupCode="main",enabled=false});
        if (response.StatusCode==HttpStatusCode.Conflict) return;
        response.EnsureSuccessStatusCode();
        Assert.False(await db.ContactTasks.AnyAsync(t=>t.Status=="open" && t.AssignedManagerId==user),
            "BR08 open task still assigned to disabled manager");
    }

    [Fact]
    public async Task BR22_PastPeriodShouldNotCountOverdueTaskCreatedAfterPeriod()
    {
        while(clock.Now.DayOfWeek!=DayOfWeek.Monday) clock.Now=clock.Now.AddDays(1);
        clock.Now=new DateTimeOffset(clock.Now.Year,clock.Now.Month,clock.Now.Day,10,0,0,TimeSpan.Zero);
        await Setup();
        id=await Request();
        var date=clock.Now.AddDays(-10);
        clock.Now=clock.Now.AddHours(2);
        Assert.True(await db.ContactTasks.AnyAsync(t=>t.DueAt<clock.Now));
        var report=await director.GetFromJsonAsync<JsonElement>($"{Staff}/reports?from={Day(date)}&until={Day(date.AddDays(1))}");
        Assert.Equal(0,report.GetProperty("requests").GetInt32());
        Assert.Equal(0,report.GetProperty("overdue").GetInt32());
    }

    [Fact]
    public async Task TC36_StoppedWorkNeedsAPathToDocumentActualHandover()
    {
        await Approved();
        await Success(BeginWork(11));
        clock.Now=clock.Now.AddMinutes(10);
        var terminate=await Post(manager,Root+"/quotes/terminate",new {version=13,number=1,
            reason="Согласовали остановку",clientAgreed=true,settled=true});
        Assert.Equal(HttpStatusCode.Conflict,terminate.StatusCode);
        var cancel=await Post(manager,Root+"/visits/cancel",new {version=13,visitId,visitVersion=3,
            confirmed=true,reason="client_request"});
        Assert.Equal(HttpStatusCode.Conflict,cancel.StatusCode);
        var abort=await Post(technician,Root+"/visits/facts",new {version=13,visitId,visitVersion=3,
            fact="released",confirmed=true,recipientChecked=true,abortReason="unsafe"});
        Assert.Equal(HttpStatusCode.Conflict,abort.StatusCode);
        await Success(Post(manager,Root+"/visits/stop",new {version=13,visitId,visitVersion=3,
            reason="Согласовали остановку",clientAgreed=true,consequencesSettled=true}));
        Assert.True(await db.Plans.AnyAsync(p=>p.VisitId==visitId && p.Status=="arrived"));
        var handover=new {version=14,visitId,visitVersion=4,performed="Подготовка",safe=true,recipientChecked=true};
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Post(technician,Root+"/visits/return",handover with { safe=false })).StatusCode);
        await Success(Post(technician,Root+"/visits/return",handover));
        Assert.Equal("terminated",(await db.Quotes.SingleAsync()).Status);
        Assert.True(await db.WorkRecords.AnyAsync(w=>w.Kind=="returned"));
        var returned = await Success(manager.GetAsync(Staff + "/handovers?status=returned"));
        Assert.Equal("returned", returned.GetProperty("items")[0].GetProperty("state").GetString());
        var delivered = await Success(manager.GetAsync(Staff + "/handovers?status=delivered"));
        Assert.Empty(delivered.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task TC51_CountOnlyDueRequests()
    {
        while(clock.Now.DayOfWeek!=DayOfWeek.Monday) clock.Now=clock.Now.AddDays(1);
        clock.Now=new DateTimeOffset(clock.Now.Year,clock.Now.Month,clock.Now.Day,10,0,0,TimeSpan.Zero);
        await Setup();
        id=await Request();
        await Request();
        clock.Now=clock.Now.AddMinutes(40);
        await Success(Post(manager,Root+"/contacts",new {version=2,result="answered",identityConfirmed=true,
            closeAs="consultation"}));
        clock.Now=clock.Now.AddMinutes(30);
        await Request();
        var report=await director.GetFromJsonAsync<JsonElement>(
            $"{Staff}/reports?from={Day(clock.Now)}&until={Day(clock.Now.AddDays(1))}");
        var sla=report.GetProperty("oneHour");
        Assert.Equal(sla.GetRawText(), report.GetProperty("onTime").GetRawText());
        Assert.Equal(1,sla.GetProperty("count").GetInt32());
        Assert.Equal(2,sla.GetProperty("total").GetInt32());
        Assert.Equal(0.5,sla.GetProperty("share").GetDouble());
    }
}
