using System.IO;
using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

/// <summary>
/// The archive: files the user keeps out of sight. They stay where they are on disk (the user's choice); in the app they
/// are left out of the list, the counts, the search, the suggestions and the people lists until the archive is opened
/// with the PIN. Nothing about it is written into the files, and their thumbnails are not kept on disk while it is closed.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _archiveOpen;
    /// <summary>True while the archive is open: the lists then show only the archived files.</summary>
    public bool ArchiveOpen
    {
        get => _archiveOpen;
        private set
        {
            if (!Set(ref _archiveOpen, value)) return;
            ThumbnailService.ArchiveOpen = value;
            Notify(nameof(ArchiveButtonText));
        }
    }

    public string ArchiveButtonText => _archiveOpen ? "🗄 Arşivi kapat" : "🗄 Arşiv";

    /// <summary>The PIN has been set (the first time something is put in the archive).</summary>
    public bool HasArchivePin => !string.IsNullOrEmpty(_db.GetSetting("archive_pin"));

    public bool CheckArchivePin(string pin) => PinHash.Check(pin, _db.GetSetting("archive_pin"));

    public void SetArchivePin(string pin) => _db.SetSetting("archive_pin", PinHash.Make(pin));

    /// <summary>Shown or hidden depending on whether the archive is open.</summary>
    private bool Visible(MediaItem m) => m.Archived == _archiveOpen;

    /// <summary>Opens the archive (the PIN has been checked by the caller).</summary>
    public void OpenArchive()
    {
        if (Edit.IsDirty) SaveEdit();
        Edit.Load(Array.Empty<MediaItem>());
        ArchiveOpen = true;
        Refresh();
        StartThumbnails(); // archived files get their thumbnails now (removed again when it closes)
        var n = _all.Count(m => m.Archived && !m.Missing);
        Status = n == 0 ? "Arşiv boş. Bir dosyayı sağ tıklayıp \"Arşive kaldır\" ile ekleyebilirsiniz." : $"Arşiv açık: {n:N0} dosya.";
    }

    public void CloseArchive()
    {
        if (!_archiveOpen) return;
        if (Edit.IsDirty) SaveEdit(offerMove: false);
        Edit.Load(Array.Empty<MediaItem>());
        ArchiveOpen = false;
        ForgetArchivedThumbs();
        if (!_closing) { Refresh(); Status = "Arşiv kapatıldı."; }
    }

    /// <summary>Puts files in the archive, or takes them out (in the archive view).</summary>
    public void SetArchived(IReadOnlyList<MediaItem> items, bool archived)
    {
        if (items.Count == 0) return;
        if (Edit.IsDirty) SaveEdit(offerMove: false);
        foreach (var m in items) m.Archived = archived;
        _db.SetArchived(items.Select(m => m.Id), archived);
        if (archived && !_archiveOpen) ForgetThumbs(items);
        Edit.Load(Array.Empty<MediaItem>());
        Refresh();
        Status = archived
            ? $"{items.Count:N0} dosya arşive kaldırıldı."
            : $"{items.Count:N0} dosya arşivden çıkarıldı; artık listede görünür.";
        // Faces: archived photos are left out of the suggestions; taken-out ones join again.
        if (archived) { _suggestByPhoto = _suggestByPhoto.Where(kv => !items.Any(m => m.Id == kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value); MatchFaces(); }
        else StartFaceScan();
    }

    /// <summary>Removes the thumbnail files of archived files (at start-up, and when the archive closes).</summary>
    private void ForgetArchivedThumbs() => ForgetThumbs(_all.Where(m => m.Archived).ToList());

    private void ForgetThumbs(IEnumerable<MediaItem> items)
    {
        foreach (var m in items)
        {
            m.Thumbnail = null;
            m.ThumbRequested = false;
            if (m.ThumbState != 1) continue;
            try { File.Delete(ThumbnailService.ThumbPath(m)); } catch (IOException) { continue; }
            m.ThumbState = 0;
            try { _db.SaveProbe(m); } catch (Exception ex) { App.Log(ex); }
        }
    }
}
