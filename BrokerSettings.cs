using Microsoft.Win32;

namespace ToprakConnect;

internal static class BrokerSettings
{
    private const string RegistryPath = @"Software\ToprakConnect";
    private const string ServerUrlValueName = "ServerUrl";
    private const string DefaultServerUrl = "https://top-connect-session-broker.onrender.com";

    public static string LoadServerUrl()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
        var savedUrl = key?.GetValue(ServerUrlValueName) as string;
        return string.IsNullOrWhiteSpace(savedUrl) ||
               string.Equals(savedUrl, "https://localhost:7080", StringComparison.OrdinalIgnoreCase)
            ? DefaultServerUrl
            : savedUrl;
    }

    public static void SaveServerUrl(string serverUrl)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath)
            ?? throw new InvalidOperationException("Could not open the current-user application settings.");
        key.SetValue(ServerUrlValueName, serverUrl, RegistryValueKind.String);
    }
}
