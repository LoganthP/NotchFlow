using Windows.Security.Credentials;

namespace NotchFlow.Windows.Security;

/// <summary>
/// Tokens for user-authorised integrations (e.g. GitHub notifications in a later milestone) are stored in the
/// Windows Credential Locker, never in settings.json. Nothing in this release stores a credential.
/// </summary>
public sealed class CredentialStore
{
    private const string ResourcePrefix = "NotchFlow/";
    private readonly PasswordVault _vault = new();

    public void Save(string integrationId, string account, string secret) =>
        _vault.Add(new PasswordCredential(ResourcePrefix + integrationId, account, secret));

    public string? TryGet(string integrationId, string account)
    {
        try
        {
            var credential = _vault.Retrieve(ResourcePrefix + integrationId, account);
            credential.RetrievePassword();
            return credential.Password;
        }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490)) // ERROR_NOT_FOUND
        {
            return null;
        }
    }

    public void Remove(string integrationId, string account)
    {
        try
        {
            _vault.Remove(_vault.Retrieve(ResourcePrefix + integrationId, account));
        }
        catch (Exception ex) when (ex.HResult == unchecked((int)0x80070490))
        {
        }
    }
}
