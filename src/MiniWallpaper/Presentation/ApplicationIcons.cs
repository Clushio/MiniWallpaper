using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace MiniWallpaper.Presentation;

internal sealed class ApplicationIcons(string directory)
{
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim extraction = new(1, 1);
    private readonly WindowsApplicationIcon source = new();

    internal sealed class Entry(string key) : INotifyPropertyChanged
    {
        public BitmapSource? Image { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged;
        internal string Key { get; } = key;
        internal string? ObservedPath { get; set; }
        internal bool Requested { get; set; }
        internal bool Loading { get; set; }

        internal void SetImage(BitmapSource image)
        {
            Image = image;
            PropertyChanged?.Invoke(this, new(nameof(Image)));
        }
    }

    internal Entry Get(string key)
    {
        var entry = EntryFor(key);
        if (!entry.Requested)
            Request(entry);
        return entry;
    }

    internal void Observe(string key, string path)
    {
        var entry = EntryFor(key);
        if (entry.Image is not null || string.Equals(entry.ObservedPath, path, StringComparison.OrdinalIgnoreCase))
            return;

        entry.ObservedPath = path;
        Request(entry);
    }

    private Entry EntryFor(string key)
    {
        if (!entries.TryGetValue(key, out var entry))
            entries.Add(key, entry = new(key));
        return entry;
    }

    private async void Request(Entry entry)
    {
        if (entry.Loading)
            return;
        entry.Requested = entry.Loading = true;
        var observedPath = entry.ObservedPath;
        try
        {
            await extraction.WaitAsync();
            try
            {
                var image = await Task.Run(() => Load(entry.Key, observedPath));
                if (image is not null)
                    entry.SetImage(image);
            }
            finally { extraction.Release(); }
        }
        finally
        {
            entry.Loading = false;
            if (entry.Image is null && entry.ObservedPath != observedPath)
                Request(entry);
        }
    }

    private BitmapSource? Load(string key, string? observedPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var path = Path.Combine(directory, hash + ".png");
        try
        {
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                if (stream.Length <= 65536)
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.StreamSource = stream;
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = 32;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
        }
        catch (Exception error) when (IsIconError(error)) { }

        var extracted = source.GetImage(key, observedPath);
        if (extracted is null)
            return null;

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(extracted));
            using (var stream = File.Create(temporary))
                encoder.Save(stream);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (IsIconError(error))
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (IsIconError(cleanup)) { }
        }
        return extracted;
    }

    internal static bool IsIconError(Exception error) =>
        error is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or System.Runtime.InteropServices.ExternalException or ArgumentException or InvalidOperationException or NotSupportedException
            or FormatException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
}
