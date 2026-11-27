using System.Windows.Media.Imaging;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Loads thumbnail images from disk only for items the UI actually shows,
/// and drops the oldest ones so memory stays small with 10k+ items.
/// </summary>
public static class ThumbnailCache
{
    private const int MaxLoaded = 800;
    private static readonly LinkedList<MediaItem> Loaded = new();
    private static readonly object Gate = new();

    /// <summary>Items the user is looking at but have no thumbnail file yet (picked up first by the generator).</summary>
    public static readonly Stack<MediaItem> Wanted = new();

    public static void Request(MediaItem m)
    {
        if (m.ThumbRequested) return;
        m.ThumbRequested = true;
        if (m.ThumbState != 1)
        {
            if (m.ThumbState == 0) lock (Wanted) Wanted.Push(m);
            m.ThumbRequested = false;
            return;
        }
        var file = ThumbnailService.ThumbPath(m);
        Task.Run(() =>
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.DecodePixelWidth = 320;
                bmp.UriSource = new Uri(file);
                bmp.EndInit();
                bmp.Freeze();
                m.Thumbnail = bmp;
                Track(m);
            }
            catch
            {
                m.ThumbRequested = false;
            }
        });
    }

    public static MediaItem? NextWanted()
    {
        lock (Wanted) return Wanted.Count > 0 ? Wanted.Pop() : null;
    }

    public static void Reload(MediaItem m)
    {
        m.ThumbRequested = false;
        Request(m);
    }

    private static void Track(MediaItem m)
    {
        lock (Gate)
        {
            Loaded.AddLast(m);
            while (Loaded.Count > MaxLoaded)
            {
                var old = Loaded.First!.Value;
                Loaded.RemoveFirst();
                old.Thumbnail = null;
                old.ThumbRequested = false;
            }
        }
    }
}
