using Mediarium.Models;
using Microsoft.Data.Sqlite;

namespace Mediarium.Data;

/// <summary>
/// One SQLite file: the videos, the photos or the music (or, without a kind, the app's settings).
/// <see cref="LibraryDb"/> puts them together. The whole library is loaded into memory at start-up
/// (12k items is tiny), so filtering never touches the disk.
/// </summary>
internal sealed class LibraryFile : IDisposable
{
    private readonly SqliteConnection _cn;
    private readonly object _lock = new();
    /// <summary>New files get numbers from here up. Each kind has its own range, so a number means the same file everywhere
    /// in the app. (Numbers from the time of the single database are lower, and were already different for every file.)</summary>
    private readonly long _firstId;

    public LibraryFile(string file, MediaKind? kind)
    {
        _firstId = kind is { } k0 ? ((int)k0 + 1) * 1_000_000_000L : 0;
        // No pooling: the file is really closed on Dispose, so it can be renamed.
        _cn = new SqliteConnection($"Data Source={file};Pooling=False");
        _cn.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;");
        Exec("CREATE TABLE IF NOT EXISTS setting(key TEXT PRIMARY KEY, value TEXT);");
        if (kind == null) return;
        Exec("""
            CREATE TABLE IF NOT EXISTS media(
              id INTEGER PRIMARY KEY,
              path TEXT NOT NULL UNIQUE COLLATE NOCASE,
              rel_dir TEXT NOT NULL, file_name TEXT NOT NULL, ext TEXT NOT NULL,
              kind INTEGER NOT NULL, size INTEGER NOT NULL, mtime INTEGER NOT NULL, added INTEGER NOT NULL,
              duration REAL NOT NULL DEFAULT 0, width INTEGER NOT NULL DEFAULT 0, height INTEGER NOT NULL DEFAULT 0,
              missing INTEGER NOT NULL DEFAULT 0, play_count INTEGER NOT NULL DEFAULT 0, last_played INTEGER,
              thumb_state INTEGER NOT NULL DEFAULT 0, title TEXT,
              rating INTEGER NOT NULL DEFAULT 0, rating_from INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS segment(
              media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
              name TEXT NOT NULL, depth INTEGER NOT NULL, via_link INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_segment_media ON segment(media_id);
            CREATE TABLE IF NOT EXISTS user_field(
              media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
              field TEXT NOT NULL, PRIMARY KEY(media_id, field));
            CREATE TABLE IF NOT EXISTS user_value(
              media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
              field TEXT NOT NULL, value TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_user_value_media ON user_value(media_id);
            CREATE TABLE IF NOT EXISTS folder_role(name TEXT PRIMARY KEY COLLATE NOCASE, role INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS file_value(
              media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
              field TEXT NOT NULL, value TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_file_value_media ON file_value(media_id);
            CREATE TABLE IF NOT EXISTS ignored_value(value TEXT PRIMARY KEY COLLATE NOCASE);
            CREATE TABLE IF NOT EXISTS move_log(
              batch INTEGER NOT NULL, media_id INTEGER NOT NULL, kind TEXT NOT NULL,
              old_path TEXT NOT NULL, new_path TEXT NOT NULL, at INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS shortcut(lnk TEXT PRIMARY KEY COLLATE NOCASE, target TEXT NOT NULL COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS ix_shortcut_target ON shortcut(target);
            CREATE TABLE IF NOT EXISTS unwritten(media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS archive(
              media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS look(
              media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE, duration REAL NOT NULL, data BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS alike(
              a INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE, b INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
              state INTEGER NOT NULL, score REAL NOT NULL, shift REAL NOT NULL, PRIMARY KEY(a, b)) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS ix_alike_b ON alike(b);
            """);
        if (kind == MediaKind.Photo)
            Exec("""
                CREATE TABLE IF NOT EXISTS face_print(
                  media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
                  name TEXT NOT NULL, box TEXT NOT NULL, print BLOB NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_face_print_media ON face_print(media_id);
                CREATE TABLE IF NOT EXISTS face_scan(media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE, at INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS face_found(
                  media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
                  box TEXT NOT NULL, print BLOB NOT NULL);
                CREATE INDEX IF NOT EXISTS ix_face_found_media ON face_found(media_id);
                CREATE TABLE IF NOT EXISTS face_auto(
                  media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
                  name TEXT NOT NULL COLLATE NOCASE, box TEXT NOT NULL, at INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS face_reject(
                  media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
                  name TEXT NOT NULL COLLATE NOCASE, box TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS face_sure(
                  media_id INTEGER NOT NULL REFERENCES media(id) ON DELETE CASCADE,
                  name TEXT NOT NULL COLLATE NOCASE, box TEXT NOT NULL, print BLOB NOT NULL, PRIMARY KEY(media_id, box));
                CREATE INDEX IF NOT EXISTS ix_face_auto_media ON face_auto(media_id);
                CREATE INDEX IF NOT EXISTS ix_face_reject_media ON face_reject(media_id);
                CREATE TABLE IF NOT EXISTS face_undo(at INTEGER PRIMARY KEY, what TEXT NOT NULL, data TEXT NOT NULL);
                """);
        // Columns added after v0.1 (older databases get them here).
        AddColumnIfMissing("media", "file_rating", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing("media", "tags_read", "INTEGER NOT NULL DEFAULT 0");
        AddColumnIfMissing("media", "taken", "INTEGER");
        AddColumnIfMissing("media", "camera", "TEXT");
        AddColumnIfMissing("media", "lat", "REAL");
        // Photos added before positions were read: read their details once more (nothing is written to them).
        if (AddColumnIfMissing("media", "lon", "REAL") && kind == MediaKind.Photo) Exec("UPDATE media SET tags_read=0");
    }

    /// <returns>True if the column was added now.</returns>
    private bool AddColumnIfMissing(string table, string column, string definition)
    {
        using var c = _cn.CreateCommand();
        c.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'";
        if (Convert.ToInt32(c.ExecuteScalar()) != 0) return false;
        Exec($"ALTER TABLE {table} ADD COLUMN {column} {definition}");
        return true;
    }

    // ---------- face prints (named faces, for suggesting names on other photos) ----------
    /// <summary>Every named face's print: which photo, whose face, the box (FaceBox.Serialize) and the print.</summary>
    public List<(long MediaId, string Name, string Box, float[] Print)> FacePrints() => ReadPrints("face_print");

    /// <summary>The faces whose name the user has checked ("yes, that's them"): the examples recognition relies on.</summary>
    public List<(long MediaId, string Name, string Box, float[] Print)> SureFaces() => ReadPrints("face_sure");

    public void AddSureFaces(IEnumerable<(long MediaId, string Name, string Box, float[] Print)> faces)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var p in faces)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "INSERT OR REPLACE INTO face_sure(media_id,name,box,print) VALUES($m,$n,$b,$p)";
                c.Parameters.AddWithValue("$m", p.MediaId);
                c.Parameters.AddWithValue("$n", p.Name);
                c.Parameters.AddWithValue("$b", p.Box);
                c.Parameters.AddWithValue("$p", Services.FaceAi.ToBytes(p.Print));
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Replaces the print of a named face by one of the model in use now.</summary>
    public void RenewFacePrint(string table, long mediaId, string box, float[] print)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = $"UPDATE {(table == "face_sure" ? "face_sure" : "face_print")} SET print=$p WHERE media_id=$m AND box=$b";
            c.Parameters.AddWithValue("$m", mediaId);
            c.Parameters.AddWithValue("$b", box);
            c.Parameters.AddWithValue("$p", Services.FaceAi.ToBytes(print));
            c.ExecuteNonQuery();
        }
    }

    private List<(long MediaId, string Name, string Box, float[] Print)> ReadPrints(string table)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = $"SELECT media_id, name, box, print FROM {table}";
            using var r = c.ExecuteReader();
            var list = new List<(long, string, string, float[])>();
            while (r.Read()) list.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), Services.FaceAi.FromBytes((byte[])r[3])));
            return list;
        }
    }

    /// <summary>Replaces one photo's face prints.</summary>
    public void SaveFacePrints(long mediaId, IEnumerable<(string Name, string Box, float[] Print)> prints)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using (var d = _cn.CreateCommand())
            {
                d.Transaction = tx;
                d.CommandText = "DELETE FROM face_print WHERE media_id=$m";
                d.Parameters.AddWithValue("$m", mediaId);
                d.ExecuteNonQuery();
            }
            foreach (var p in prints)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "INSERT INTO face_print(media_id,name,box,print) VALUES($m,$n,$b,$p)";
                c.Parameters.AddWithValue("$m", mediaId);
                c.Parameters.AddWithValue("$n", p.Name);
                c.Parameters.AddWithValue("$b", p.Box);
                c.Parameters.AddWithValue("$p", Services.FaceAi.ToBytes(p.Print));
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Adds one named face's print (a suggestion the user confirmed).</summary>
    public void AddFacePrint(long mediaId, string name, string box, float[] print) => AddFacePrints(new[] { (mediaId, name, box, print) });

    /// <summary>Adds named faces' prints in one go (replacing a print of the same box).</summary>
    public void AddFacePrints(IEnumerable<(long MediaId, string Name, string Box, float[] Print)> prints)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var p in prints)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "DELETE FROM face_print WHERE media_id=$m AND box=$b; INSERT INTO face_print(media_id,name,box,print) VALUES($m,$n,$b,$p)";
                c.Parameters.AddWithValue("$m", p.MediaId);
                c.Parameters.AddWithValue("$n", p.Name);
                c.Parameters.AddWithValue("$b", p.Box);
                c.Parameters.AddWithValue("$p", Services.FaceAi.ToBytes(p.Print));
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---------- faces found by the background scan ----------
    /// <summary>All faces found so far, by photo (box = FaceBox.Serialize() without a name). Photos scanned without faces are included, empty.</summary>
    public Dictionary<long, List<(string Box, float[] Print)>> FoundFaces()
    {
        lock (_lock)
        {
            var d = new Dictionary<long, List<(string, float[])>>();
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = "SELECT media_id FROM face_scan";
                using var r = c.ExecuteReader();
                while (r.Read()) d[r.GetInt64(0)] = new();
            }
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = "SELECT media_id, box, print FROM face_found";
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    var id = r.GetInt64(0);
                    if (!d.TryGetValue(id, out var list)) d[id] = list = new();
                    list.Add((r.GetString(1), Services.FaceAi.FromBytes((byte[])r[2])));
                }
            }
            return d;
        }
    }

    /// <summary>These photos have to be scanned for faces again.</summary>
    public void ForgetFoundFaces(IEnumerable<long> mediaIds)
    {
        foreach (var id in mediaIds) Text("DELETE FROM face_found WHERE media_id=$t; DELETE FROM face_scan WHERE media_id=$t", id);
    }

    /// <summary>Stores what the scan found in one photo (replacing an earlier scan) and marks it scanned.</summary>
    public void SaveFoundFaces(long mediaId, IEnumerable<(string Box, float[] Print)> faces)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using (var c = _cn.CreateCommand())
            {
                c.Transaction = tx;
                c.CommandText = "DELETE FROM face_found WHERE media_id=$m; INSERT OR REPLACE INTO face_scan(media_id,at) VALUES($m,$t)";
                c.Parameters.AddWithValue("$m", mediaId);
                c.Parameters.AddWithValue("$t", DateTime.UtcNow.Ticks);
                c.ExecuteNonQuery();
            }
            foreach (var f in faces)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "INSERT INTO face_found(media_id,box,print) VALUES($m,$b,$p)";
                c.Parameters.AddWithValue("$m", mediaId);
                c.Parameters.AddWithValue("$b", f.Box);
                c.Parameters.AddWithValue("$p", Services.FaceAi.ToBytes(f.Print));
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Names the app added by itself (not yet checked by the user), or that the user said were wrong.</summary>
    public List<(long MediaId, string Name, string Box)> FaceMarks(string table)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = $"SELECT media_id, name, box FROM {(table == "auto" ? "face_auto" : "face_reject")}";
            using var r = c.ExecuteReader();
            var list = new List<(long, string, string)>();
            while (r.Read()) list.Add((r.GetInt64(0), r.GetString(1), r.GetString(2)));
            return list;
        }
    }

    public void AddFaceMark(string table, long mediaId, string name, string box) => AddFaceMarks(table, new[] { (mediaId, name, box) });

    public void AddFaceMarks(string table, IEnumerable<(long MediaId, string Name, string Box)> marks)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            var now = DateTime.UtcNow.Ticks;
            foreach (var m in marks)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = table == "auto"
                    ? "INSERT INTO face_auto(media_id,name,box,at) VALUES($m,$n,$b,$t)"
                    : "INSERT INTO face_reject(media_id,name,box) VALUES($m,$n,$b)";
                c.Parameters.AddWithValue("$m", m.MediaId);
                c.Parameters.AddWithValue("$n", m.Name);
                c.Parameters.AddWithValue("$b", m.Box);
                if (table == "auto") c.Parameters.AddWithValue("$t", now);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <param name="name">Null: every name the app added to this photo.</param>
    public void RemoveFaceAuto(long mediaId, string? name) => RemoveFaceAutos(new[] { (mediaId, name) });

    public void RemoveFaceAutos(IEnumerable<(long MediaId, string? Name)> marks)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var m in marks)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = m.Name == null ? "DELETE FROM face_auto WHERE media_id=$m" : "DELETE FROM face_auto WHERE media_id=$m AND name=$n";
                c.Parameters.AddWithValue("$m", m.MediaId);
                if (m.Name != null) c.Parameters.AddWithValue("$n", m.Name);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---------- undo for names changed in the training window ----------
    private static readonly (string Table, string Extra)[] FaceTables =
        { ("face_print", "print, 0"), ("face_sure", "print, 0"), ("face_auto", "NULL, at"), ("face_reject", "NULL, 0") };

    public List<LibraryDb.FaceRow> FaceRows(IReadOnlySet<long> mediaIds)
    {
        lock (_lock)
        {
            var list = new List<LibraryDb.FaceRow>();
            foreach (var (table, extra) in FaceTables)
            {
                using var c = _cn.CreateCommand();
                c.CommandText = $"SELECT media_id, name, box, {extra} FROM {table}";
                using var r = c.ExecuteReader();
                while (r.Read())
                    if (mediaIds.Contains(r.GetInt64(0)))
                        list.Add(new LibraryDb.FaceRow(table, r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : (byte[])r[3], r.GetInt64(4)));
            }
            return list;
        }
    }

    /// <summary>Takes out the rows a change had added and puts back the ones it had removed; anything else is left alone.</summary>
    public void RestoreFaceRows(IEnumerable<LibraryDb.FaceRow> added, IEnumerable<LibraryDb.FaceRow> before)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var (row, back) in added.Select(r => (r, false)).Concat(before.Select(r => (r, true))))
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                const string here = "media_id=$m AND name=$n AND box=$b";
                c.CommandText = !back ? $"DELETE FROM {row.Table} WHERE {here}"
                    : row.Table switch
                    {
                        "face_print" => $"INSERT INTO face_print(media_id,name,box,print) SELECT $m,$n,$b,$p WHERE NOT EXISTS(SELECT 1 FROM face_print WHERE {here})",
                        "face_sure" => "INSERT OR IGNORE INTO face_sure(media_id,name,box,print) VALUES($m,$n,$b,$p)",
                        "face_auto" => $"INSERT INTO face_auto(media_id,name,box,at) SELECT $m,$n,$b,$t WHERE NOT EXISTS(SELECT 1 FROM face_auto WHERE {here})",
                        _ => $"INSERT INTO face_reject(media_id,name,box) SELECT $m,$n,$b WHERE NOT EXISTS(SELECT 1 FROM face_reject WHERE {here})",
                    };
                c.Parameters.AddWithValue("$m", row.MediaId);
                c.Parameters.AddWithValue("$n", row.Name);
                c.Parameters.AddWithValue("$b", row.Box);
                if (back && row.Print != null) c.Parameters.AddWithValue("$p", row.Print);
                if (back && row.Table == "face_auto") c.Parameters.AddWithValue("$t", row.At);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Keeps what a change of names needs to be undone (the last 20 changes).</summary>
    public void SaveFaceUndo(string what, string data)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "INSERT OR REPLACE INTO face_undo(at,what,data) VALUES($t,$w,$d); DELETE FROM face_undo WHERE at NOT IN (SELECT at FROM face_undo ORDER BY at DESC LIMIT 20)";
            c.Parameters.AddWithValue("$t", DateTime.UtcNow.Ticks);
            c.Parameters.AddWithValue("$w", what);
            c.Parameters.AddWithValue("$d", data);
            c.ExecuteNonQuery();
        }
    }

    public (long At, string What)? LastFaceUndo()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT at, what FROM face_undo ORDER BY at DESC LIMIT 1";
            using var r = c.ExecuteReader();
            return r.Read() ? (r.GetInt64(0), r.GetString(1)) : null;
        }
    }

    public string FaceUndoData(long at) => Text("SELECT data FROM face_undo WHERE at=$t", at) ?? "";
    public void DropFaceUndo(long at) => Text("DELETE FROM face_undo WHERE at=$t", at);

    private string? Text(string sql, long t)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = sql;
            c.Parameters.AddWithValue("$t", t);
            return c.ExecuteScalar() as string;
        }
    }

    // ---------- similar files ----------
    /// <summary>What the videos look like over time (see VideoLook), with the length they had when they were read.</summary>
    public Dictionary<long, (double Duration, byte[] Data)> Looks()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT media_id, duration, data FROM look";
            using var r = c.ExecuteReader();
            var d = new Dictionary<long, (double, byte[])>();
            while (r.Read()) d[r.GetInt64(0)] = (r.GetDouble(1), (byte[])r[2]);
            return d;
        }
    }

    public void SaveLook(long mediaId, double duration, byte[] data)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "INSERT OR REPLACE INTO look(media_id,duration,data) VALUES($m,$l,$d)";
            c.Parameters.AddWithValue("$m", mediaId);
            c.Parameters.AddWithValue("$l", duration);
            c.Parameters.AddWithValue("$d", data);
            c.ExecuteNonQuery();
        }
    }

    /// <summary>The pairs compared so far.</summary>
    public List<Services.AlikeRow> AlikeRows()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT a, b, state, score, shift FROM alike";
            using var r = c.ExecuteReader();
            var list = new List<Services.AlikeRow>();
            while (r.Read()) list.Add(new(r.GetInt64(0), r.GetInt64(1), (Services.AlikeState)r.GetInt32(2), r.GetDouble(3), r.GetDouble(4)));
            return list;
        }
    }

    public void SaveAlike(IEnumerable<Services.AlikeRow> rows)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var row in rows)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "INSERT OR REPLACE INTO alike(a,b,state,score,shift) VALUES($a,$b,$s,$q,$o)";
                c.Parameters.AddWithValue("$a", row.A);
                c.Parameters.AddWithValue("$b", row.B);
                c.Parameters.AddWithValue("$s", (int)row.State);
                c.Parameters.AddWithValue("$q", row.Score);
                c.Parameters.AddWithValue("$o", row.Shift);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---------- files still to be written (the app may be closed in the middle of a long list) ----------
    public void AddUnwritten(IEnumerable<long> ids)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var id in ids)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = "INSERT OR IGNORE INTO unwritten(media_id) VALUES($m)";
                c.Parameters.AddWithValue("$m", id);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void RemoveUnwritten(long id) => Text("DELETE FROM unwritten WHERE media_id=$t", id);

    public HashSet<long> Unwritten()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT media_id FROM unwritten";
            using var r = c.ExecuteReader();
            var set = new HashSet<long>();
            while (r.Read()) set.Add(r.GetInt64(0));
            return set;
        }
    }

    /// <summary>Many photos at once, in one transaction.</summary>
    public void KeepFacePrints(IEnumerable<(long MediaId, IReadOnlyCollection<string> Boxes)> photos)
    {
        lock (_lock)
        {
            Exec("BEGIN");
            try { foreach (var p in photos) KeepFacePrints(p.MediaId, p.Boxes); }
            finally { Exec("COMMIT"); }
        }
    }

    /// <summary>Drops a photo's prints whose face no longer has that name (the person was taken out of the photo).</summary>
    public void KeepFacePrints(long mediaId, IReadOnlyCollection<string> boxes)
    {
        KeepPrints("face_print", mediaId, boxes);
        KeepPrints("face_sure", mediaId, boxes);
    }

    private void KeepPrints(string table, long mediaId, IReadOnlyCollection<string> boxes)
    {
        lock (_lock)
        {
            var have = new List<(long RowId, string Box)>();
            using (var q = _cn.CreateCommand())
            {
                q.CommandText = $"SELECT rowid, box FROM {table} WHERE media_id=$m";
                q.Parameters.AddWithValue("$m", mediaId);
                using var r = q.ExecuteReader();
                while (r.Read()) have.Add((r.GetInt64(0), r.GetString(1)));
            }
            foreach (var h in have.Where(h => !boxes.Contains(h.Box)))
            {
                using var d = _cn.CreateCommand();
                d.CommandText = $"DELETE FROM {table} WHERE rowid=$r";
                d.Parameters.AddWithValue("$r", h.RowId);
                d.ExecuteNonQuery();
            }
        }
    }

    // ---------- organize history (for undo) ----------
    public void SaveMoveBatch(long batch, IEnumerable<Services.MoveRecord> records)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using var c = _cn.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT INTO move_log(batch,media_id,kind,old_path,new_path,at) VALUES($b,$m,$k,$o,$n,$t)";
            var pb = c.Parameters.Add(new SqliteParameter { ParameterName = "$b" });
            var pm = c.Parameters.Add(new SqliteParameter { ParameterName = "$m" });
            var pk = c.Parameters.Add(new SqliteParameter { ParameterName = "$k" });
            var po = c.Parameters.Add(new SqliteParameter { ParameterName = "$o" });
            var pn = c.Parameters.Add(new SqliteParameter { ParameterName = "$n" });
            var pt = c.Parameters.Add(new SqliteParameter { ParameterName = "$t" });
            foreach (var r in records)
            {
                pb.Value = batch; pm.Value = r.MediaId; pk.Value = r.Kind; po.Value = r.OldPath; pn.Value = r.NewPath; pt.Value = DateTime.UtcNow.Ticks;
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Where the videos without a photo were put (they have no values of their own to tell it).</summary>
    public HashSet<string> MovedVideos()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT new_path FROM move_log WHERE kind='video'";
            using var r = c.ExecuteReader();
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (r.Read()) set.Add(r.GetString(0));
            return set;
        }
    }

    /// <summary>Where moved files came from: the old path and the file's number, the oldest move first.</summary>
    public List<(string OldPath, long MediaId)> MovedFiles()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT old_path, media_id FROM move_log WHERE kind='file' ORDER BY batch, rowid";
            using var r = c.ExecuteReader();
            var list = new List<(string, long)>();
            while (r.Read()) list.Add((r.GetString(0), r.GetInt64(1)));
            return list;
        }
    }

    /// <summary>The most recent organize: its number, time and moves (in the order they were made).</summary>
    public (long batch, DateTime at, List<Services.MoveRecord> records)? LastMoveBatch()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT batch, media_id, kind, old_path, new_path, at FROM move_log WHERE batch=(SELECT MAX(batch) FROM move_log) ORDER BY rowid";
            using var r = c.ExecuteReader();
            long batch = 0; DateTime at = default; var list = new List<Services.MoveRecord>();
            while (r.Read())
            {
                batch = r.GetInt64(0); at = new DateTime(r.GetInt64(5), DateTimeKind.Utc);
                list.Add(new Services.MoveRecord(r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4)));
            }
            return list.Count == 0 ? null : (batch, at, list);
        }
    }

    public void DeleteMoveBatch(long batch)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "DELETE FROM move_log WHERE batch=$b";
            c.Parameters.AddWithValue("$b", batch);
            c.ExecuteNonQuery();
        }
    }

    // ---------- tags read from the files ----------
    /// <summary>Stores what was read from the files' own tags.</summary>
    public void SaveFileTags(IEnumerable<MediaItem> items)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using var up = _cn.CreateCommand();
            up.Transaction = tx;
            up.CommandText = "UPDATE media SET file_rating=$r, tags_read=$t, taken=$tk, camera=$cam, lat=$lat, lon=$lon WHERE id=$id; DELETE FROM file_value WHERE media_id=$id;";
            var tk = up.Parameters.Add(new SqliteParameter { ParameterName = "$tk" });
            var cam = up.Parameters.Add(new SqliteParameter { ParameterName = "$cam" });
            var lat = up.Parameters.Add(new SqliteParameter { ParameterName = "$lat" });
            var lon = up.Parameters.Add(new SqliteParameter { ParameterName = "$lon" });
            var r = up.Parameters.Add(new SqliteParameter { ParameterName = "$r" });
            var t = up.Parameters.Add(new SqliteParameter { ParameterName = "$t" });
            var id = up.Parameters.Add(new SqliteParameter { ParameterName = "$id" });
            using var ins = _cn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO file_value(media_id,field,value) VALUES($id,$f,$v)";
            var iid = ins.Parameters.Add(new SqliteParameter { ParameterName = "$id" });
            var f = ins.Parameters.Add(new SqliteParameter { ParameterName = "$f" });
            var v = ins.Parameters.Add(new SqliteParameter { ParameterName = "$v" });
            foreach (var m in items)
            {
                r.Value = m.FileRating; t.Value = m.TagsRead ? 1 : 0; id.Value = m.Id;
                tk.Value = m.Taken is { } when ? when.Ticks : DBNull.Value;
                cam.Value = (object?)m.Camera ?? DBNull.Value;
                lat.Value = (object?)m.Position?.Lat ?? DBNull.Value;
                lon.Value = (object?)m.Position?.Lon ?? DBNull.Value;
                up.ExecuteNonQuery();
                foreach (var (field, list) in m.FileValues)
                    foreach (var value in list) { iid.Value = m.Id; f.Value = field; v.Value = value; ins.ExecuteNonQuery(); }
            }
            tx.Commit();
        }
    }

    public HashSet<string> LoadIgnoredValues()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT value FROM ignored_value";
            using var rd = c.ExecuteReader();
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (rd.Read()) set.Add(rd.GetString(0));
            return set;
        }
    }

    public void SetIgnoredValues(IEnumerable<string> values)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using (var d = _cn.CreateCommand()) { d.Transaction = tx; d.CommandText = "DELETE FROM ignored_value"; d.ExecuteNonQuery(); }
            using var c = _cn.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT OR IGNORE INTO ignored_value(value) VALUES($v)";
            var p = c.Parameters.Add(new SqliteParameter { ParameterName = "$v" });
            foreach (var v in values) { p.Value = v; c.ExecuteNonQuery(); }
            tx.Commit();
        }
    }

    private void Exec(string sql)
    {
        using var c = _cn.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    // ---------- settings ----------
    public string? GetSetting(string key)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT value FROM setting WHERE key=$k";
            c.Parameters.AddWithValue("$k", key);
            return c.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string? value)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "INSERT INTO setting(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v";
            c.Parameters.AddWithValue("$k", key);
            c.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
            c.ExecuteNonQuery();
        }
    }

    // ---------- shortcuts (.lnk files and what they point to) ----------
    /// <summary>Replaces the stored shortcut list with the one found by the latest scan.</summary>
    public void SaveShortcuts(IEnumerable<(string Lnk, string Target)> links)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using (var d = _cn.CreateCommand()) { d.Transaction = tx; d.CommandText = "DELETE FROM shortcut"; d.ExecuteNonQuery(); }
            using var c = _cn.CreateCommand();
            c.Transaction = tx;
            c.CommandText = "INSERT OR REPLACE INTO shortcut(lnk,target) VALUES($l,$t)";
            var l = c.Parameters.Add(new SqliteParameter { ParameterName = "$l" });
            var t = c.Parameters.Add(new SqliteParameter { ParameterName = "$t" });
            foreach (var (lnk, target) in links) { l.Value = lnk; t.Value = target; c.ExecuteNonQuery(); }
            tx.Commit();
        }
    }

    /// <summary>Every shortcut found by the last scan: the video it points to and the .lnk file.</summary>
    public List<(string Target, string Lnk)> AllShortcuts()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT target, lnk FROM shortcut";
            using var r = c.ExecuteReader();
            var list = new List<(string, string)>();
            while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
            return list;
        }
    }

    public List<string> ShortcutsTo(string target)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT lnk FROM shortcut WHERE target=$t";
            c.Parameters.AddWithValue("$t", target);
            using var r = c.ExecuteReader();
            var list = new List<string>();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    public void DeleteShortcutRows(IEnumerable<string> lnkPaths)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "DELETE FROM shortcut WHERE lnk=$l";
            var p = c.Parameters.Add(new SqliteParameter { ParameterName = "$l" });
            foreach (var l in lnkPaths) { p.Value = l; c.ExecuteNonQuery(); }
        }
    }

    public void RetargetShortcuts(string oldTarget, string newTarget)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "UPDATE shortcut SET target=$n WHERE target=$o";
            c.Parameters.AddWithValue("$n", newTarget);
            c.Parameters.AddWithValue("$o", oldTarget);
            c.ExecuteNonQuery();
        }
    }

    // ---------- folder roles ----------
    /// <summary>The meanings the user picked for folder names, for this kind of files.</summary>
    public List<(string Name, FolderRole Role)> LoadFolderRoles()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT name, role FROM folder_role";
            using var r = c.ExecuteReader();
            var list = new List<(string, FolderRole)>();
            while (r.Read()) list.Add((r.GetString(0), (FolderRole)r.GetInt32(1)));
            return list;
        }
    }

    public void SetFolderRole(string name, FolderRole role)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = role == FolderRole.Auto
                ? "DELETE FROM folder_role WHERE name=$n"
                : "INSERT INTO folder_role(name,role) VALUES($n,$r) ON CONFLICT(name) DO UPDATE SET role=$r";
            c.Parameters.AddWithValue("$n", name);
            c.Parameters.AddWithValue("$r", (int)role);
            c.ExecuteNonQuery();
        }
    }

    // ---------- media ----------
    // ---------- the archive (files kept out of sight until the PIN is given) ----------
    public HashSet<long> ArchivedIds()
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "SELECT media_id FROM archive";
            using var r = c.ExecuteReader();
            var set = new HashSet<long>();
            while (r.Read()) set.Add(r.GetInt64(0));
            return set;
        }
    }

    public void SetArchived(IEnumerable<long> ids, bool archived)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var id in ids)
            {
                using var c = _cn.CreateCommand();
                c.Transaction = tx;
                c.CommandText = archived ? "INSERT OR IGNORE INTO archive(media_id) VALUES($m)" : "DELETE FROM archive WHERE media_id=$m";
                c.Parameters.AddWithValue("$m", id);
                c.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public List<MediaItem> LoadAll()
    {
        lock (_lock)
        {
            var byId = new Dictionary<long, MediaItem>();
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = """
                    SELECT id,path,rel_dir,file_name,ext,kind,size,mtime,added,duration,width,height,
                           missing,play_count,last_played,thumb_state,title,rating,rating_from,file_rating,tags_read,taken,camera,lat,lon FROM media
                    """;
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    var m = new MediaItem
                    {
                        Id = r.GetInt64(0), Path = r.GetString(1), RelativeDir = r.GetString(2),
                        FileName = r.GetString(3), Extension = r.GetString(4), Kind = (MediaKind)r.GetInt32(5),
                        Size = r.GetInt64(6), Modified = new DateTime(r.GetInt64(7)), Added = new DateTime(r.GetInt64(8)),
                        Duration = r.GetDouble(9), Width = r.GetInt32(10), Height = r.GetInt32(11),
                        Missing = r.GetInt32(12) != 0, PlayCount = r.GetInt32(13),
                        LastPlayed = r.IsDBNull(14) ? null : new DateTime(r.GetInt64(14)),
                        ThumbState = r.GetInt32(15),
                    };
                    if (!r.IsDBNull(16)) m.Title = r.GetString(16);
                    m.RatingFrom = (RatingSource)r.GetInt32(18);
                    m.FileRating = r.GetInt32(19);
                    m.TagsRead = r.GetInt32(20) != 0;
                    if (!r.IsDBNull(21)) m.Taken = new DateTime(r.GetInt64(21), DateTimeKind.Utc);
                    if (!r.IsDBNull(22)) m.Camera = r.GetString(22);
                    if (!r.IsDBNull(23) && !r.IsDBNull(24)) m.Position = (r.GetDouble(23), r.GetDouble(24));
                    m.Rating = r.GetInt32(17);
                    byId[m.Id] = m;
                }
            }
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = "SELECT media_id,name,depth,via_link FROM segment";
                using var r = c.ExecuteReader();
                while (r.Read())
                    if (byId.TryGetValue(r.GetInt64(0), out var m))
                        m.Segments = [.. m.Segments, new FolderSegment(r.GetString(1), r.GetInt32(2), r.GetInt32(3) != 0)];
            }
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = "SELECT media_id,field,value FROM file_value ORDER BY rowid";
                using var r = c.ExecuteReader();
                while (r.Read())
                    if (byId.TryGetValue(r.GetInt64(0), out var m))
                    {
                        var f = r.GetString(1);
                        if (!m.FileValues.TryGetValue(f, out var l)) m.FileValues[f] = l = new List<string>();
                        l.Add(r.GetString(2));
                    }
            }
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = "SELECT media_id,field FROM user_field";
                using var r = c.ExecuteReader();
                while (r.Read())
                    if (byId.TryGetValue(r.GetInt64(0), out var m)) m.UserFields.Add(r.GetString(1));
            }
            using (var c = _cn.CreateCommand())
            {
                c.CommandText = "SELECT media_id,field,value FROM user_value ORDER BY rowid";
                using var r = c.ExecuteReader();
                while (r.Read())
                    if (byId.TryGetValue(r.GetInt64(0), out var m))
                    {
                        var f = r.GetString(1);
                        if (!m.UserValues.TryGetValue(f, out var l)) m.UserValues[f] = l = new List<string>();
                        l.Add(r.GetString(2));
                    }
            }
            return byId.Values.ToList();
        }
    }

    /// <summary>Inserts or updates file facts and folder segments for many items in one transaction.</summary>
    public void SaveScanned(IEnumerable<MediaItem> items)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            using var up = _cn.CreateCommand();
            up.Transaction = tx;
            up.CommandText = """
                INSERT INTO media(id,path,rel_dir,file_name,ext,kind,size,mtime,added,duration,width,height,missing,thumb_state,rating,rating_from,tags_read)
                VALUES(CASE WHEN $id=0 THEN (SELECT MAX($first, COALESCE(MAX(id),0)+1) FROM media) ELSE $id END,$path,$rel,$fn,$ext,$kind,$size,$mtime,$added,$dur,$w,$h,$miss,$ts,$rating,$rf,$tr)
                ON CONFLICT(id) DO UPDATE SET path=$path,rel_dir=$rel,file_name=$fn,ext=$ext,kind=$kind,size=$size,added=$added,
                  mtime=$mtime,duration=$dur,width=$w,height=$h,missing=$miss,thumb_state=$ts,rating=$rating,rating_from=$rf,tags_read=$tr
                ON CONFLICT(path) DO UPDATE SET rel_dir=$rel,file_name=$fn,ext=$ext,kind=$kind,size=$size,
                  mtime=$mtime,missing=$miss
                RETURNING id
                """;
            var p = new Dictionary<string, SqliteParameter>();
            foreach (var n in new[] { "$id", "$path", "$rel", "$fn", "$ext", "$kind", "$size", "$mtime", "$added", "$dur", "$w", "$h", "$miss", "$ts", "$rating", "$rf", "$tr" })
                p[n] = up.Parameters.Add(new SqliteParameter { ParameterName = n }); // type inferred from value

            up.Parameters.AddWithValue("$first", _firstId);

            using var delSeg = _cn.CreateCommand();
            delSeg.Transaction = tx;
            delSeg.CommandText = "DELETE FROM segment WHERE media_id=$id";
            var dsId = delSeg.Parameters.Add("$id", SqliteType.Integer);

            using var insSeg = _cn.CreateCommand();
            insSeg.Transaction = tx;
            insSeg.CommandText = "INSERT INTO segment(media_id,name,depth,via_link) VALUES($id,$n,$d,$v)";
            var isId = insSeg.Parameters.Add("$id", SqliteType.Integer);
            var isN = insSeg.Parameters.Add("$n", SqliteType.Text);
            var isD = insSeg.Parameters.Add("$d", SqliteType.Integer);
            var isV = insSeg.Parameters.Add("$v", SqliteType.Integer);

            foreach (var m in items)
            {
                p["$id"].Value = m.Id; p["$path"].Value = m.Path; p["$rel"].Value = m.RelativeDir;
                p["$fn"].Value = m.FileName; p["$ext"].Value = m.Extension; p["$kind"].Value = (int)m.Kind;
                p["$size"].Value = m.Size; p["$mtime"].Value = m.Modified.Ticks; p["$added"].Value = m.Added.Ticks;
                p["$dur"].Value = m.Duration; p["$w"].Value = m.Width; p["$h"].Value = m.Height;
                p["$miss"].Value = m.Missing ? 1 : 0; p["$ts"].Value = m.ThumbState;
                p["$rating"].Value = m.Rating; p["$rf"].Value = (int)m.RatingFrom; p["$tr"].Value = m.TagsRead ? 1 : 0;
                try
                {
                    // A new item whose path is already stored (e.g. a scan racing a rename) takes over the existing row.
                    m.Id = Convert.ToInt64(up.ExecuteScalar());
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // constraint: skip this one, keep the rest
                {
                    Mediarium.App.Log(new IOException($"Kayıt atlandı ({m.Path}): {ex.Message}"));
                    continue;
                }

                dsId.Value = m.Id; delSeg.ExecuteNonQuery();
                foreach (var s in m.Segments)
                {
                    isId.Value = m.Id; isN.Value = s.Name; isD.Value = s.Depth; isV.Value = s.ViaShortcut ? 1 : 0;
                    insSeg.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
    }

    public void SaveProbe(MediaItem m)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "UPDATE media SET duration=$d,width=$w,height=$h,thumb_state=$t WHERE id=$id";
            c.Parameters.AddWithValue("$d", m.Duration);
            c.Parameters.AddWithValue("$w", m.Width);
            c.Parameters.AddWithValue("$h", m.Height);
            c.Parameters.AddWithValue("$t", m.ThumbState);
            c.Parameters.AddWithValue("$id", m.Id);
            c.ExecuteNonQuery();
        }
    }

    /// <summary>Saves user edits (title, rating, typed values) for the given items.</summary>
    public void SaveUserEdits(IEnumerable<MediaItem> items)
    {
        lock (_lock)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var m in items)
            {
                using (var c = _cn.CreateCommand())
                {
                    c.Transaction = tx;
                    c.CommandText = """
                        UPDATE media SET title=$t, rating=$r, rating_from=$rf, play_count=$pc, last_played=$lp WHERE id=$id;
                        DELETE FROM user_field WHERE media_id=$id;
                        DELETE FROM user_value WHERE media_id=$id;
                        """;
                    c.Parameters.AddWithValue("$t", (object?)m.RawTitle ?? DBNull.Value);
                    c.Parameters.AddWithValue("$r", m.Rating);
                    c.Parameters.AddWithValue("$rf", (int)m.RatingFrom);
                    c.Parameters.AddWithValue("$pc", m.PlayCount);
                    c.Parameters.AddWithValue("$lp", (object?)m.LastPlayed?.Ticks ?? DBNull.Value);
                    c.Parameters.AddWithValue("$id", m.Id);
                    c.ExecuteNonQuery();
                }
                foreach (var f in m.UserFields)
                {
                    using var c = _cn.CreateCommand();
                    c.Transaction = tx;
                    c.CommandText = "INSERT INTO user_field(media_id,field) VALUES($id,$f)";
                    c.Parameters.AddWithValue("$id", m.Id);
                    c.Parameters.AddWithValue("$f", f);
                    c.ExecuteNonQuery();
                    if (!m.UserValues.TryGetValue(f, out var vals)) continue;
                    foreach (var v in vals)
                    {
                        using var cv = _cn.CreateCommand();
                        cv.Transaction = tx;
                        cv.CommandText = "INSERT INTO user_value(media_id,field,value) VALUES($id,$f,$v)";
                        cv.Parameters.AddWithValue("$id", m.Id);
                        cv.Parameters.AddWithValue("$f", f);
                        cv.Parameters.AddWithValue("$v", v);
                        cv.ExecuteNonQuery();
                    }
                }
            }
            tx.Commit();
        }
    }

    // ---------- splitting the single database of older versions (see LibraryDb.SplitOldLibrary) ----------
    public long Count(string sql)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = sql;
            return Convert.ToInt64(c.ExecuteScalar());
        }
    }

    public bool HasTable(string name) => Count($"SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='{name}'") > 0;

    /// <summary>This file is a copy of the old database with everything in it: only one kind (or only the settings) stays.</summary>
    public void KeepOnly(MediaKind? kind)
    {
        lock (_lock)
        {
            if (kind is not { } k)
            {
                var tables = new List<string>();
                using (var c = _cn.CreateCommand())
                {
                    c.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name<>'setting' AND name NOT LIKE 'sqlite_%'";
                    using var r = c.ExecuteReader();
                    while (r.Read()) tables.Add(r.GetString(0));
                }
                // media last: the others refer to it.
                foreach (var t in tables.OrderBy(t => t == "media")) Exec($"DROP TABLE {t}");
            }
            else
            {
                Exec("BEGIN");
                Exec($"DELETE FROM media WHERE kind<>{(int)k}"); // everything known about those files goes with them
                foreach (var t in new[] { "segment", "user_field", "user_value", "file_value", "archive", "unwritten", "move_log" })
                    Exec($"DELETE FROM {t} WHERE media_id NOT IN (SELECT id FROM media)");
                Exec("DELETE FROM setting");
                // Older versions kept one meaning of a folder name for all kinds, later ones a list with the kind.
                if (HasTable("kind_folder_role"))
                    Exec($"DELETE FROM folder_role; INSERT INTO folder_role(name, role) SELECT name, role FROM kind_folder_role WHERE kind={(int)k}; DROP TABLE kind_folder_role;");
                if (k != MediaKind.Photo)
                    foreach (var t in new[] { "face_print", "face_scan", "face_found", "face_auto", "face_reject", "face_sure", "face_undo" }) Exec($"DROP TABLE IF EXISTS {t}");
                Exec("COMMIT");
            }
            Exec("VACUUM; PRAGMA wal_checkpoint(TRUNCATE);");
        }
    }

    /// <summary>Writes a complete copy of this database to a new file.</summary>
    public void CopyTo(string file)
    {
        lock (_lock)
        {
            using var c = _cn.CreateCommand();
            c.CommandText = "VACUUM INTO $f";
            c.Parameters.AddWithValue("$f", file);
            c.ExecuteNonQuery();
        }
    }

    public void Dispose() => _cn.Dispose();
}
