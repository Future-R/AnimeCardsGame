using System;
using System.IO;
using CardGame.Core.Replay;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AnimeCardsGame.App;

public static class ReplayStorage
{
    public const string DirectoryPath = "user://replays";
    public const string Extension = ".acgreplay";

    public static string Save(ReplayDocument replay)
    {
        string folder = ProjectSettings.GlobalizePath(DirectoryPath);
        Directory.CreateDirectory(folder);
        string name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}{Extension}";
        string destination = Path.Combine(folder, name);
        string temporaryPath = destination + ".tmp";
        try
        {
            using (var stream = File.Open(temporaryPath, FileMode.CreateNew, System.IO.FileAccess.Write))
            {
                ReplayFile.Write(stream, replay);
            }
            File.Move(temporaryPath, destination);
            return $"{DirectoryPath}/{name}";
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public static ReplayDocument Load(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) throw new IOException("无法打开录像文件。");
        ulong length = file.GetLength();
        if (length == 0 || length > ReplayFile.MaxFileBytes)
            throw new InvalidDataException("录像文件大小无效。");
        byte[] bytes = file.GetBuffer((long)length);
        if ((ulong)bytes.Length != length) throw new IOException("读取录像文件失败。");
        using var stream = new MemoryStream(bytes, writable: false);
        return ReplayFile.Read(stream);
    }
}
