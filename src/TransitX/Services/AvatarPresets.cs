using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace TransitX.Services;

/// <summary>Illustrated avatars a member can pick instead of uploading a photo.</summary>
public static class AvatarPresets
{
    public static IReadOnlyList<AvatarPreset> All { get; } =
    [
        new("short-hair", "Man with short hair"),
        new("beard-glasses", "Man with a beard and glasses"),
        new("curly-hair", "Man with curly hair"),
        new("cap", "Man in a cap"),
        new("hijab", "Woman in a hijab"),
        new("long-hair", "Woman with long hair")
    ];

    public static bool Exists(string? key) => All.Any(preset => preset.Key == key);
}

public sealed record AvatarPreset(string Key, string Label)
{
    /// <summary>The image's path under the web root.</summary>
    public string ImagePath => $"images/avatars/{Key}.svg";
}

/// <summary>Reads preset avatar images from the web root once and keeps them with a content tag.</summary>
public sealed class AvatarImages(IWebHostEnvironment environment)
{
    private readonly ConcurrentDictionary<string, (byte[] Content, string ETag)> images = new();

    public (byte[] Content, string ETag) Get(AvatarPreset preset) => images.GetOrAdd(preset.Key, _ =>
    {
        var file = environment.WebRootFileProvider.GetFileInfo(preset.ImagePath);
        if (!file.Exists) throw new FileNotFoundException("A preset avatar image is missing.", preset.ImagePath);
        using var stream = file.CreateReadStream();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var content = buffer.ToArray();
        return (content, $"\"a{Convert.ToHexString(SHA256.HashData(content))[..16]}\"");
    });
}
