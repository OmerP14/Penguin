using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Penguin.Features;

internal sealed record SearchHit(string Path, string Name, long Size, DateTime Modified, bool IsFolder);

/// <summary>
/// Dosya arama. İki adım:
///  1) Windows Search dizini (SystemIndex) — anında sonuç. OLE DB NuGet paketi gerektirdiği için
///     Windows'un içindeki ADO COM bileşeni (ADODB.Connection) üzerinden sorgulanır.
///  2) Dizin geride kalabildiği için Masaüstü / Belgeler / İndirilenler'de hızlı tarama
///     (iptal edilebilir, gereksiz klasörlere girmez). Sadece kullanıcı arama yapınca çalışır.
/// </summary>
internal static class FileSearch
{
    public const int MaxResults = 500;

    private const string IndexConnection = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    /// <summary>Taramada içine girilmeyen klasörler (çok büyük ve aranan şey nadiren içlerinde).</summary>
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".svn", ".vs", ".idea", "bin", "obj", "__pycache__",
        ".venv", "venv", "Library", "Temp", "Intermediate", "DerivedDataCache", ".gradle",
    };

    private const int MaxScanDepth = 10;

    public static string[] SplitTerms(string query) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
             .Select(Fold).ToArray();

    /// <summary>Dosya adı tüm kelimeleri içeriyor mu? (büyük-küçük harf ve Türkçe I/İ/ı duyarsız)</summary>
    public static bool Matches(string name, string[] foldedTerms)
    {
        string n = Fold(name);
        foreach (var t in foldedTerms)
            if (!n.Contains(t, StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>Karşılaştırma için normalleştir: Türkçe I/İ/ı → i, sonra küçük harf.</summary>
    private static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            sb.Append(c is 'I' or 'İ' or 'ı' ? 'i' : char.ToLowerInvariant(c));
        return sb.ToString();
    }

    // ───────────── 1) Windows Search dizini ─────────────

    /// <summary>Dizinden arar. Dizin kapalı / erişilemezse null döner.</summary>
    public static List<SearchHit>? SearchIndex(string rawQuery, CancellationToken ct)
    {
        var words = rawQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return new List<SearchHit>();

        var where = new StringBuilder("SCOPE='file:'");
        foreach (var w in words)
            where.Append(" AND System.FileName LIKE '%").Append(EscapeLike(w)).Append("%'");

        string sql =
            $"SELECT TOP {MaxResults} System.ItemUrl, System.FileName, System.Size, System.DateModified, System.FileAttributes " +
            $"FROM SystemIndex WHERE {where} ORDER BY System.DateModified DESC";

        var type = Type.GetTypeFromProgID("ADODB.Connection");
        if (type is null)
            return null;

        // Not: C# 'dynamic' KULLANILMAZ — çalışma anı derleyicisini (Microsoft.CSharp +
        // System.Linq.Expressions) yükler, CPU sıçratır ve birkaç MB RAM'de kalır.
        // Bunun yerine düz IDispatch çağrısı (InvokeMember) yeterli.
        object? conn = null;
        object? rs = null;
        try
        {
            conn = Activator.CreateInstance(type)!;
            Com.Call(conn, "Open", IndexConnection);
            rs = Com.Call(conn, "Execute", sql)!;

            var hits = new List<SearchHit>();
            if ((bool)Com.Get(rs, "EOF")!)
                return hits;

            // Tüm satırları tek COM çağrısıyla al: object[alan, satır]
            if (Com.Call(rs, "GetRows") is not object[,] rows)
                return hits;

            int rowCount = rows.GetLength(1);
            for (int r = 0; r < rowCount && !ct.IsCancellationRequested; r++)
            {
                string? path = UrlToPath(rows[0, r] as string);
                if (path == null)
                    continue;

                string name = rows[1, r] as string ?? System.IO.Path.GetFileName(path);
                object? size = rows[2, r];
                object? date = rows[3, r];
                object? attrs = rows[4, r];

                bool isFolder = attrs is not null and not DBNull && (Convert.ToUInt32(attrs) & 0x10) != 0;
                long len = size is null or DBNull ? 0 : Convert.ToInt64(size);
                DateTime modified = date is DateTime d
                    ? DateTime.SpecifyKind(d, DateTimeKind.Utc).ToLocalTime() // dizin UTC döner
                    : DateTime.MinValue;

                hits.Add(new SearchHit(path, name, len, modified, isFolder));
            }
            return hits;
        }
        catch
        {
            return null; // Windows Search servisi kapalı vb. → sadece tarama kullanılır
        }
        finally
        {
            if (rs != null) { try { Com.Call(rs, "Close"); } catch { } Marshal.FinalReleaseComObject(rs); }
            if (conn != null) { try { Com.Call(conn, "Close"); } catch { } Marshal.FinalReleaseComObject(conn); }
        }
    }

    /// <summary>Hafif geç bağlamalı COM çağrıları (IDispatch).</summary>
    private static class Com
    {
        public static object? Call(object target, string method, params object?[] args) =>
            target.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, target, args);

        public static object? Get(object target, string property) =>
            target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, null);
    }

    /// <summary>Windows Search SQL'inde LIKE için kaçış: ' → '', joker karakterler köşeli parantez içine.</summary>
    private static string EscapeLike(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            switch (c)
            {
                case '\'': sb.Append("''"); break;
                case '%': sb.Append("[%]"); break;
                case '_': sb.Append("[_]"); break;
                case '[': sb.Append("[[]"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>"file:C:/Users/x/a.txt" → "C:\Users\x\a.txt". (System.ItemPathDisplay yerelleştirilmiş gelir, kullanılamaz.)</summary>
    private static string? UrlToPath(string? url)
    {
        if (string.IsNullOrEmpty(url) || !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return null;
        return url.Substring(5).Replace('/', '\\');
    }

    // ───────────── 2) Kullanıcı klasörlerinde hızlı tarama ─────────────

    public static IEnumerable<string> UserRoots()
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        };
        return roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Kullanıcı klasörlerini gezer, eşleşenleri döndürür. Erişilemeyen yerler sessizce atlanır.</summary>
    public static IEnumerable<SearchHit> ScanUserFolders(string[] foldedTerms, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.System | FileAttributes.Hidden,
        };

        foreach (var root in UserRoots())
        {
            var stack = new Stack<(DirectoryInfo dir, int depth)>();
            stack.Push((new DirectoryInfo(root), 0));

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested)
                    yield break;

                var (dir, depth) = stack.Pop();
                IEnumerable<FileSystemInfo> entries;
                try { entries = dir.EnumerateFileSystemInfos("*", options).ToList(); }
                catch { continue; }

                foreach (var e in entries)
                {
                    bool isDir = (e.Attributes & FileAttributes.Directory) != 0;
                    if (Matches(e.Name, foldedTerms))
                        yield return new SearchHit(e.FullName, e.Name, isDir ? 0 : ((FileInfo)e).Length, e.LastWriteTime, isDir);

                    // Junction/symlink'lere girme (döngü olmasın), gereksiz klasörleri atla.
                    if (isDir && depth < MaxScanDepth &&
                        (e.Attributes & FileAttributes.ReparsePoint) == 0 &&
                        !SkipDirs.Contains(e.Name))
                    {
                        stack.Push(((DirectoryInfo)e, depth + 1));
                    }
                }
            }
        }
    }
}
