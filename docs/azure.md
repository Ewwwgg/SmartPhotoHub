# Розгортання SmartPhotoHub в Azure

Інструкція для активної підписки з підтвердженими квотами. Хмарне розгортання й запити до Azure AI Vision **не перевірені**. Локальна модель, локальний SQL Server і локальні скриншоти не є доказом роботи служб Azure.

## 1. Перевірте квоти, регіон і вартість

- **Azure AI Vision → Image Analysis, Free F0**: [офіційна ціна](https://azure.microsoft.com/pricing/details/computer-vision/) вказує 5 000 транзакцій на місяць і 20 за хвилину для F0 у підтримуваних регіонах. Запит з двома можливостями **Caption + Tags** рахується як дві транзакції. Якщо не застосовується інше навантаження, це до 2 500 таких запитів на місяць і до 10 за хвилину. Перевірте, що обраний регіон одночасно підтримує F0 і [Caption](https://learn.microsoft.com/azure/ai-services/computer-vision/concept-describe-images-40). Не замінюйте відсутній F0 на S1 без погодження. [Image Analysis 4.0 заплановано вимкнути 25 вересня 2028 року](https://learn.microsoft.com/azure/ai-services/computer-vision/overview-image-analysis); конфігурація призначена для навчальної демонстрації, не для нового довгострокового продакшну.
- **App Service Free F1**: перевірте доступність Linux і стека .NET у вашому регіоні. F1 має обмеження ресурсів й не гарантує можливості приватного VNet-підключення. [Швидкий старт .NET](https://learn.microsoft.com/azure/app-service/app-service-web-get-started-dotnet).
- **Azure SQL Database free tier**: створіть саме базу зі спеціальною пропозицією, якщо вона доступна в підписці, і виберіть варіант **автоматично призупиняти базу після вичерпання безкоштовного ліміту**, а не продовжувати за оплату. [Офіційні умови](https://learn.microsoft.com/azure/azure-sql/database/free-tier) / [FAQ](https://learn.microsoft.com/azure/azure-sql/database/free-tier-faq): 100 000 vCore-секунд, 32 ГБ даних і 32 ГБ резервних копій на місяць для кожної бази пропозиції; Azure for Students **Starter** несумісний. Це не гарантує наявності пропозиції для будь-якої іншої підписки.
- **Azure Key Vault** не входить до F0/F1: [операції можуть тарифікуватися окремо](https://azure.microsoft.com/pricing/details/key-vault/). Перевірте також мережу, сховище й діагностику. За відсутності дозволеного бюджету не створюйте платних ресурсів. Бюджет і сповіщення не є жорстким лімітом.

## 2. Створіть і налаштуйте ресурси після погодження

1. Створіть окрему навчальну Resource Group, Web App (Code, Linux, потрібний .NET stack), Vision і Azure SQL Database. У Web App увімкніть **HTTPS Only** і в **Authentication** налаштуйте вимогу входу Microsoft Entra (доступ тільки для дозволених користувачів): у навчального застосунку немає власних облікових записів або розмежування учасників, а відкритий сайт дасть стороннім змогу читати/видаляти фото та витрачати квоту. Увімкніть **Identity → System assigned**; саме її використовуватимуть Key Vault і (за налаштуванням нижче) Azure SQL.
2. Для Azure AI Vision використовуйте endpoint виду `https://<resource>.cognitiveservices.azure.com/` без шляху, параметрів або ключа в URL. У хмарному режимі оброблене зображення без вихідних метаданих передається Vision; зменшіть файл, якщо оброблений результат перевищив ліміт SDK (6 МБ). Використовуйте власні тестові зображення без приватної інформації. Vision повертає підпис і теги англійською; інтерфейс застосунку залишається українським.
3. Для **Azure SQL** налаштуйте адміністратора Microsoft Entra для логічного сервера, TLS та мережевий доступ. За публічного endpoint дозвольте лише потрібні IP (поточні вихідні IP вебзастосунку й IP адміністратора на час розгортання), а не всі служби Azure. Не вимикайте перевірку сертифіката. Приватна мережа потребує сумісних плану й налаштувань.
4. Застосуйте міграції окремим обліковим записом адміністратора/розгортання до запуску вебсайту. У локальному PowerShell під відповідним адміністратором Entra, якщо Azure CLI є дозволеним джерелом облікових даних:

```powershell
az login
$env:ConnectionStrings__DefaultConnection = 'Server=tcp:<server>.database.windows.net,1433;Database=<db>;Authentication=Active Directory Default;Encrypt=True;TrustServerCertificate=False;'
dotnet run --project ./src/SmartPhotoHub.Web -- --migrate
Remove-Item Env:ConnectionStrings__DefaultConnection
```

Для подальших операцій з'єднайтеся саме з цільовою БД як Microsoft Entra адміністратор і створіть користувача ідентичності Web App:

```sql
CREATE USER [<ім’я-системної-ідентичності-web-app>] FROM EXTERNAL PROVIDER;
GRANT SELECT, INSERT, DELETE ON OBJECT::dbo.Photos TO [<ім’я-системної-ідентичності-web-app>];
GRANT SELECT, INSERT ON OBJECT::dbo.PhotoTags TO [<ім’я-системної-ідентичності-web-app>];
```

Зображення (VARBINARY(MAX)), описи й теги зберігаються в SQL; окреме сховище файлів не потрібне. Видалення фото каскадно прибирає теги. Розгортальна ідентичність має права змінювати схему; робоча не має DDL-прав і не запускає міграції. [Приклад Microsoft для EF і керованої ідентичності](https://learn.microsoft.com/azure/app-service/tutorial-connect-msi-sql-database).

## 3. Key Vault, конфігурація і публікація

За погодженої вартості створіть **окремий** Key Vault, модель доступу **Azure RBAC**. Додайте запис `Vision--ApiKey` безпосередньо через Portal; значення беріть із **Vision → Keys and Endpoint**. Не копіюйте його у репозиторій, чат, командний рядок, логи чи скриншоти. Опційний запис `ConnectionStrings--DefaultConnection` відповідає за конфігурацію SQL. Для паролів або інших конфіденційних даних використовуйте Vault, а не App Settings або Git.

У **Key Vault → Access control (IAM)** призначте системній ідентичності Web App роль [Key Vault Secrets User](https://learn.microsoft.com/azure/role-based-access-control/built-in-roles/security#key-vault-secrets-user) **на рівні окремого Vault**. Роль дозволяє List метаданих і Get значень, але не зміну секретів. Провайдер конфігурації спочатку перелічує метадані, тому права лише на окремі секрети не покривають List. Vault має бути присвячений цьому застосунку; фільтр імен у коді не замінює RBAC.

App Service **Environment variables**:

| Назва | Значення |
| --- | --- |
| `Vision__Provider` | `Azure` |
| `Vision__Endpoint` | `https://<resource>.cognitiveservices.azure.com/` |
| `KeyVault__Enabled` | `true` |
| `KeyVault__VaultUri` | `https://<vault-name>.vault.azure.net/` |
| `ConnectionStrings__DefaultConnection` | Пароль не потрібен для SQL через Managed Identity: `Server=tcp:<server>.database.windows.net,1433;Database=<db>;Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False;`; альтернативно конфігурація може надходити через секрет Vault, а не з цієї змінної. |

Для Azure вкажіть середовище **Production**. Не передавайте Azure-ключ з браузера. Якщо Vault увімкнено, застосунок не використовує резервний `Vision:ApiKey` з нижчих джерел налаштувань. Якщо бюджет чи мережа не дозволяють Key Vault, не вважайте Managed Identity перевіреною. Зарезервуйте локальні User Secrets для розробки; локальний режим F0 не споживає.

Публікуйте лише файли збірки, не сирий клон і не локальні фото/секрети. Приклад з кореня репозиторію:

```powershell
dotnet publish ./src/SmartPhotoHub.Web/SmartPhotoHub.Web.csproj -c Release -r linux-x64 --self-contained false -o ./publish
Compress-Archive -Path ./publish/* -DestinationPath ./smartphotohub.zip -Force
az webapp deploy --resource-group '<resource-group>' --name '<app-name>' --src-path ./smartphotohub.zip --type zip
```

Відкрийте HTTPS-адресу Web App, завантажте власне тестове фото, перевірте джерело «Azure AI Vision», непорожні опис і теги, повторне відкриття галереї та пошук. Фіксуйте тільки справжній браузерний результат і несекретні назви/тарифи ресурсів. Не показуйте ключі, рядок підключення чи вміст секретів на скриншотах. Якщо сервіс повертає 429, зачекайте і перевірте квоту, не перемикайтеся на платний тариф автоматично.
