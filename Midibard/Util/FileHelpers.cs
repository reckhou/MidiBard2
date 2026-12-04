using System.IO;
using System.Text;

namespace MidiBard.Util;

/// <summary>File helpers specific to MidiBard. JSON files: <see cref="ZuneCommon.Util.JsonFile"/>.</summary>
public class FileHelpers
{
    public static bool IsDirectory(string path)
    {
        var attrs = File.GetAttributes(path);
        return (attrs & FileAttributes.Directory) == FileAttributes.Directory;
    }

    public static Encoding GetEncoding(string filename)
    {
        using var reader = new StreamReader(filename, detectEncodingFromByteOrderMarks: true);
        reader.Peek(); // trigger BOM detection
        return reader.CurrentEncoding;
    }
}

