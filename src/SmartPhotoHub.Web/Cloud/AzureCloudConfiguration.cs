using Azure;
using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace SmartPhotoHub.Web.Cloud;

public static class AzureCloudConfiguration
{
    private static readonly HashSet<string> VaultNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Vision--ApiKey",
        "ConnectionStrings--DefaultConnection"
    };

    public static void AddSmartPhotoVault(this ConfigurationManager config)
    {
        if (!config.GetValue<bool>("KeyVault:Enabled"))
            return;

        if (!Uri.TryCreate(config["KeyVault:VaultUri"], UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0
            || uri.AbsolutePath != "/"
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0
            || !uri.IdnHost.EndsWith(".vault.azure.net", StringComparison.OrdinalIgnoreCase)
            || uri.IdnHost.Count(c => c == '.') != 3)
            throw new InvalidOperationException("Налаштуйте HTTPS-адресу Azure Key Vault.");

        // Never inherit a lower-priority development API key in managed identity mode.
        // A SQL connection string without a password may still be set in App Service
        // for Authentication=Active Directory Managed Identity.
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["Vision:ApiKey"] = null });
        try
        {
            var options = new SecretClientOptions();
            options.Diagnostics.IsLoggingContentEnabled = false;
            var secretClient = new SecretClient(uri,
                new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned), options);
            config.AddAzureKeyVault(secretClient, new AzureKeyVaultConfigurationOptions
            {
                Manager = new AllowlistedSecretManager()
            });
        }
        catch (Exception ex) when (ex is RequestFailedException or AuthenticationFailedException)
        {
            throw new InvalidOperationException("Не вдалося підключити Key Vault. Перевірте Managed Identity, роль і мережу.");
        }
    }

    private sealed class AllowlistedSecretManager : KeyVaultSecretManager
    {
        public override bool Load(SecretProperties secret)
            => secret.Enabled is not false && VaultNames.Contains(secret.Name);
    }
}
