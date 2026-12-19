# SmartPhotoHub

Навчальне завдання IT STEP: адаптивна україномовна фотогалерея на **ASP.NET Core MVC (.NET 8), EF Core та Microsoft SQL Server**. Фото отримує автоматичний опис, теги та оцінки моделі. Пошук працює за описом і тегами, натискання на тег фільтрує добірку, а видалення прибирає фото разом з тегами.

| Режим | Моделі | Що перевірено |
| --- | --- | --- |
| **Local** (за замовчуванням) | ViT–GPT2 для опису, YOLOX-Nano для тегів; моделі виконуються на CPU через ONNX Runtime | Реальний інференс, SQL Server 2022 і сценарії Chromium |
| **Azure** | Azure AI Vision Image Analysis 4.0, SDK `Azure.AI.Vision.ImageAnalysis`, можливості Caption і Tags | Застосунок підготовлено; хмарні запити та розгортання наживо не перевірено (у перевіреному каталозі Azure не було підписок) |

Інтерфейс український, а сирі описи й теги обох провайдерів англійські. Оцінки тегів не є гарантією точності. Локальний генератор не повертає каліброваної впевненості для цілого опису, тому це значення не вигадується. На Azure воно береться з відповіді API. Якість окремих тегів і описів залежить від сюжету; цей проєкт не вимірює точність на контрольній вибірці.

## Локальний запуск (Windows)

Потрібні .NET 8 SDK, Python 3.12 і Microsoft SQL Server 2022 або Docker Desktop (Linux containers на x86-64). .NET 8 використано за умовою; для нового публічного розгортання виберіть підтримуваний реліз після оновлення проєкту.

1. З кореня репозиторію в окремому вікні запустіть [локальний аналізатор](local-vision/README.md). Під час першого запуску його команда `--setup` завантажує ваги, далі аналіз працює без зовнішніх запитів.
2. В іншому PowerShell з кореня репозиторію запустіть SQL Server. Команда нижче генерує **локальний** пароль, не друкуючи його. Після запуску SQL має приймати з'єднання на 127.0.0.1:1433:

   ```powershell
   $env:MSSQL_SA_PASSWORD = 'PhotoDev!9' + [guid]::NewGuid().ToString('N')
   docker compose up -d
   $env:ConnectionStrings__DefaultConnection = "Server=tcp:127.0.0.1,1433;Database=SmartPhotoHub;User Id=sa;Password=$($env:MSSQL_SA_PASSWORD);Encrypt=True;TrustServerCertificate=True;"
   ```

   SQL Server Developer призначений для розробки. `TrustServerCertificate=True` використовуйте **тільки** для локального контейнера з самопідписаним сертифікатом. Для вже наявного SQL Server пропустіть Docker і налаштуйте свій рядок підключення як змінну середовища або через [.NET User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) у середовищі `Development`. Повторно використовуючи той самий Docker volume, використовуйте початковий пароль: нова змінна не змінює вже створений логін.

3. Застосуйте міграцію та завантажте п’ять демо-фото через **той самий аналізатор**, що й форма завантаження. Дані не заповнюються наперед написаними тегами.

   ```powershell
   dotnet run --project src/SmartPhotoHub.Web -- --migrate "--seed-demo=$((Resolve-Path ./demo/photos).Path)"
   dotnet run --project src/SmartPhotoHub.Web -- --urls http://127.0.0.1:5085
   ```

4. Відкрийте [галерею](http://127.0.0.1:5085). Для пошуку після заповнення демо спробуйте `coffee`, а для фільтра натисніть тег `cup`. У режимі Azure фактичні описи/теги можуть відрізнятися. [Джерела й ліцензії п’яти фото](docs/photos.md).

У Linux команди `docker compose` і `dotnet run` ті самі; змінні задавайте через `export` чи User Secrets, а шлях до демо передайте як `"--seed-demo=$PWD/demo/photos"`. У .NET застосунок використовує стандартні ключі `ConnectionStrings__DefaultConnection`, `Vision__Provider` і `Vision__LocalEndpoint`. Ключі Azure не потрібні локально. Не комітьте файли з обліковими даними.

## Архітектура та безпека

- `Photo` зберігає назву, ідентифікатор, дату, опис і дані JPEG/PNG в `varbinary(max)`. `PhotoTag` пов'язаний через FK з каскадним видаленням. Зберігання байтів у SQL усуває ризик, що запис видалено, а окремий файл залишився. Список читає метадані, не байти.
- Сервер перевіряє розширення й реальний формат, розмір до 8 МБ та не більше 12 Мп. Зображення декодується і повторно кодується без вихідних метаданих. При помилці аналізатора фото не записується. Форми захищені antiforgery, завантаження обмежене за розміром та одночасністю.
- LINQ `Contains` шукає за описом або тегами, `Any(t => t.Name == tag)` накладає точний фільтр. Обидва виконуються в SQL Server; пошук нечутливий до регістру. Результат обмежено 120 найновішими фото.
- Навчальний застосунок не має власних облікових записів. **Не відкривайте запис і видалення анонімно в Інтернеті.** Для Azure інструкція вимагає ввімкнути App Service Authentication до публічного використання. У сховище або в Azure сервіс надсилайте лише дозволені зображення.

## Azure

[Інструкція з App Service, Azure SQL, Key Vault / Managed Identity та перевіркою F0](docs/azure.md). Рядок підключення Azure SQL може бути безпарольним; Azure Vision API key у Vault. Підключення Vault не ввімкнене локально. F0 для аналізу не означає, що App Service, SQL чи Vault також безкоштовні.

## Перевірки і докази

Перевірено Release-збірку .NET 8 (0 помилок, 0 попереджень), міграцію EF Core та реальний SQL Server 2022 Developer 16.0.4315.2. Після видалення тестового фото прямий SQL-запит підтвердив 0 пов'язаних тегів; п'ять демо-фото та сім тегів залишились і відображались після перезапуску сайту. У Chromium пройшли пошук за описом, пошук за тегом, натискання на тег, перегляд і видалення, мобільний вигляд та відхилення неприпустимих завантажень. SDK Azure окремо перевірено з тестовим HTTP-транспортом, не з хмарним ресурсом.

```sh
dotnet restore src/SmartPhotoHub.Web --locked-mode
dotnet build src/SmartPhotoHub.Web -c Release --no-restore
dotnet tool restore
dotnet ef migrations has-pending-model-changes --project src/SmartPhotoHub.Web
python -m pip install playwright Pillow
python -m playwright install chromium
python tests/verify.py
```

Браузерну перевірку виконуйте на окремій тестовій базі, що містить рівно п’ять демо-записів, у локальному режимі. Скрипт створює та видаляє власне тестове фото. `SMARTPHOTO_TEST_URL` дозволяє змінити адресу. [Ідемпотентний SQL-скрипт міграції](docs/migrations.sql).

| Реальні скріншоти Chromium | Файл |
| --- | --- |
| Галерея з п’ятьма фото | [01-gallery](Screenshots/01-gallery.webp) |
| Форма завантаження | [02-upload](Screenshots/02-upload.webp) |
| Опис і теги після реального аналізу | [03-analysis](Screenshots/03-analysis.webp) |
| Пошук `coffee` | [04-search](Screenshots/04-search.webp) |
| Фільтр за тегом `cup` | [05-tag-filter](Screenshots/05-tag-filter.webp) |
| Мобільна галерея | [06-mobile](Screenshots/06-mobile.webp) |
