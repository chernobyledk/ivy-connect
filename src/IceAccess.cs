using System;
using System.IO;
using System.Security.Cryptography;
using System.Xml.Serialization;

internal static class IceAccess
{
    internal const string FileName = "ice-access.dpapi";
    private const string Version = "ivy-ice-v1";
    private static readonly XmlSerializer Codec = new XmlSerializer(typeof(string));

    internal static bool IsUnlocked(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return false;
        try { return ModelSettingsFile.ReadEncrypted<string>(path, Codec) == Version; }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
            ex is CryptographicException || ex is InvalidOperationException) { return false; }
    }

    internal static bool Unlock(string folder, string text)
    {
        var code = (text ?? "").Trim();
        if (code != "冰上" && !String.Equals(code, "ivy", StringComparison.OrdinalIgnoreCase)) return false;
        ModelSettingsFile.WriteEncrypted(Path.Combine(folder, FileName), Codec, Version);
        return true;
    }
}
