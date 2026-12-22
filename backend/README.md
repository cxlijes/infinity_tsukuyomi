# Infinity Tsukuyomi · Серверный API

[Правила студии, этапы работ, уведомления, фото и синхронизация](OPERATIONS.md)

[Вход сотрудников и права доступа](STAFF.md) · [Клиенты и автомобили](CUSTOMERS.md) · [Очередь и обработка заявок](REQUESTS.md) · [Календарь и бронирование](CALENDAR.md) · [Осмотр, смета, работа и выдача](QUOTES.md) · [Миграции](src/Infinity.Infrastructure/Migrations)

ASP.NET Core 10, EF Core и PostgreSQL 17. Команды выполняются из `backend` в PowerShell. Нужен .NET 10 SDK. Docker Compose нужен только для запуска локальной базы в контейнере.

## Локальный запуск

Для нового тома задайте пароль один раз и сохраните его локально вне Git. При повторном запуске используйте тот же пароль. Пример рассчитан на пароль из букв и цифр.

```powershell
$env:POSTGRES_PASSWORD = Read-Host "Пароль локальной PostgreSQL" -MaskInput
docker compose up -d --wait
$env:ConnectionStrings__Studio = "Host=127.0.0.1;Port=55432;Database=infinity;Username=infinity;Password=$env:POSTGRES_PASSWORD"
dotnet tool restore
dotnet restore
dotnet ef database update --project src/Infinity.Infrastructure --startup-project src/Infinity.Api
dotnet run --project src/Infinity.Api
```

При наличии PostgreSQL можно пропустить Docker и задать свою строку подключения.
Проверка базы доступна по [GET /health](http://127.0.0.1:5080/health).
В Development доступен [Scalar](http://127.0.0.1:5080/scalar/v1) по [контракту сайта](../frontend/openapi.yaml), который копируется при сборке.

## Как отправить тестовую заявку

По умолчанию новые заявки отклоняются с `503 INTAKE_CLOSED`. Для теста на локальной базе остановите API и задайте временные параметры. График и редакция ниже условные. Для запуска на сайте потребуются утверждённые документы и фактические настройки студии.

```powershell
$env:Intake__Open = "true"
$env:Intake__ConsentRevision = "test-v1"
$env:Intake__Schedule__TimeZone = "Asia/Yekaterinburg"
$env:Intake__Schedule__Opens = "09:00"
$env:Intake__Schedule__Closes = "18:00"
$env:Intake__Schedule__Days__0 = "Monday"
$env:Intake__Schedule__Days__1 = "Tuesday"
dotnet run --project src/Infinity.Api
```

В другом окне PowerShell выполните запросы с одной cookie и одним ключом.

```powershell
$api = "http://127.0.0.1:5080/api/v1"
Invoke-RestMethod "$api/catalog" -SessionVariable studio
$headers = @{ "Idempotency-Key" = [guid]::NewGuid().ToString() }
$body = @{
    intent = "estimate"
    serviceId = "ppf"
    variantIds = @("front")
    phone = "+79000000000"
    consent = @{ accepted = $true; revision = "test-v1" }
} | ConvertTo-Json
Invoke-RestMethod "$api/web/requests" -Method Post -WebSession $studio -Headers $headers -ContentType application/json -Body $body
Invoke-RestMethod "$api/web/submission" -WebSession $studio -Headers $headers
```

- `GET /catalog` выдаёт защищённую cookie `web_session` до отправки заявки. Этот шаг обязателен. Без сеанса POST возвращает 401. Вне Development требуется HTTPS. Для сохранения сеансов между перезапусками храните ключи ASP.NET Data Protection на постоянном носителе.
- В пределах одного сеанса первая подача возвращает 201, повтор с теми же данными — 200, изменённая команда с тем же ключом — 409. Каждая самостоятельная заявка получает новый ключ. Телефон не используется для объединения заявок.
- При потере ответа запросите статус по прежнему ключу. Чужой или отсутствующий сеанс получает 404. Статус 404 сам по себе не доказывает отказ. После утраты сеанса или истечения 24 часов не повторяйте отправку автоматически.
- Визит не создаётся. Заявка, версия согласия, задача первого контакта, событие и снимок квитанции сохраняются атомарно. Поддерживается один дневной интервал для указанных дней недели. Срок ответа составляет час с момента приёма в рабочее время и 24 часа в остальных случаях.

## Настройки записи и расчёта

Укажите часовой пояс `Calendar__TimeZone` либо `Intake__Schedule__TimeZone`. Руководитель публикует смены осмотра и работы через [календарь](CALENDAR.md). Для выпуска и принятия смет задайте утверждённые `Quotes__Currency` и `Quotes__MaxTotal`. Без них сервер отклоняет цену. Примеры команд, права и отчёт руководителя описаны в [QUOTES.md](QUOTES.md).

## Тесты

```powershell
dotnet test --filter FullyQualifiedName~DeadlineTests
# Только для выделенной локальной тестовой БД
$env:INFINITY_TEST_DB = $env:ConnectionStrings__Studio
dotnet test
```

Интеграционные тесты запускают API через WebApplicationFactory и накатывают миграции в отдельную случайную схему PostgreSQL для каждого теста. Пользователю БД нужны права на создание схем. После проверки тест удаляет свою схему.
