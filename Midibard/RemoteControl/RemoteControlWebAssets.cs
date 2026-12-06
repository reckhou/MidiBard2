using System.Threading.Tasks;

using ZuneCommon.Web;

namespace MidiBard.RemoteControl;

internal interface IRemoteControlWebAssetProvider
{
    Task<WebAsset?> GetInstrumentIconAsync(int iconId);
}

/// <summary>Maps request paths to the web UI embedded under <c>RemoteControl/Web/</c>.</summary>
internal static class RemoteControlWebAssets
{
    private static readonly EmbeddedWebAssets Assets =
        new(typeof(RemoteControlWebAssets).Assembly, "RemoteControl.Web.");

    public static bool TryGet(string requestPath, out WebAsset asset)
    {
        asset = null!;
        return TryGetRelativePath(requestPath, out var relativePath) &&
            Assets.TryGet(relativePath, out asset);
    }

    private static bool TryGetRelativePath(string requestPath, out string relativePath)
    {
        relativePath = requestPath switch
        {
            "/" or "/index.html" or "/docs" or "/docs/" => "index.html",
            "/request" or "/request/" => "requests.html",
            "/app.js" => "app.js",
            "/requests.js" => "requests.js",
            "/styles.css" => "styles.css",
            "/plugin-icon.png" => "plugin-icon.png",
            "/licenses/preact.txt" => "vendor/preact/LICENSE.txt",
            _ => string.Empty,
        };

        if (relativePath.Length > 0)
            return true;

        return EmbeddedWebAssets.TryMapPrefix(requestPath, "/vendor/preact/", out relativePath) ||
            EmbeddedWebAssets.TryMapPrefix(requestPath, "/shared/", out relativePath);
    }
}
