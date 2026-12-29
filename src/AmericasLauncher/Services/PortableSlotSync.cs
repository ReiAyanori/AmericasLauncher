// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Runner = AmericasLauncher.Services.SharedSaves.Runner;
using Origin = AmericasLauncher.Services.SaveBackupStore.SaveOrigin;
using Slot = AmericasLauncher.Services.SaveBackupStore.SharedSlot;

namespace AmericasLauncher.Services;

// Portable launchers require actual directories. Synchronize whole SARC containers only;
// all replacements retain the previous directory outside saves, on the same volume.
internal sealed class PortableSlotSync(string indexRoot)
{
    internal sealed record State(bool Enabled, string Central, string Title, Origin StartedFrom,
        List<Runner> Members, Dictionary<string, string> Baseline);
    internal sealed record Change(int RootIndex, string Relative, string? Before, string After, int Number);
    internal sealed record Transaction(string Id, State Next, List<Change> Changes);
    private sealed record Entry(string Path, string Hash, string Logical);
    private static readonly StringComparer Equal = StringComparer.OrdinalIgnoreCase;
    private static readonly Regex Sarc = new(@"^SARC[0-9]{4}(?:~[^\\/]+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private string Index => Path.Combine(indexRoot, "portable-sync.json");
    private string Journal => Path.Combine(indexRoot, "portable-sync.pending.json");
    internal bool Pending => File.Exists(Journal);
    internal string Data(State state) => Path.Combine(state.Central, "saves");

    private static T? ReadFile<T>(string path) where T : class
    {
        FolderTransfer.CheckPath(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) return null;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked synchronization record: " + path);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path))
            ?? throw new IOException("Unreadable portable save synchronization record: " + path);
    }
    internal State? Read() => ReadFile<State>(Index);
    internal State? DisplayState() => Read() ?? ReadFile<Transaction>(Journal)?.Next;

    internal IDisposable Acquire()
    {
        FolderTransfer.CheckPath(indexRoot);
        Directory.CreateDirectory(indexRoot);
        FolderTransfer.CheckPath(indexRoot);
        try { return new FileStream(Path.Combine(indexRoot, "portable-sync.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Portable save synchronization is busy. Close the native launcher and game first.", ex); }
    }

    private static void Write<T>(string path, T data)
    {
        FolderTransfer.CheckPath(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0)
            throw new IOException("Linked synchronization record: " + path);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, data);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    internal static string SuggestedCentral(IReadOnlyList<Runner> members, string fallback)
    {
        var folders = members.Select(r => r.Id.StartsWith("external:", StringComparison.OrdinalIgnoreCase)
            ? r.Id["external:".Length..] : "").ToList();
        if (folders.Count > 0 && folders.All(Path.IsPathFullyQualified))
        {
            var parent = Path.GetDirectoryName(folders[0]);
            if (parent != null && folders.All(f => Equal.Equals(Path.GetDirectoryName(f), parent)))
                return Path.Combine(parent, "shared-saves");
        }
        return Path.Combine(fallback, "portable-shared-saves");
    }

    private static bool Overlap(string a, string b) => Equal.Equals(a,b) ||
        a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
        b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static string SafeRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException("Choose a full local directory: " + path);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (new DriveInfo(Path.GetPathRoot(full)!).DriveType == DriveType.Network) throw new IOException("Network save folders are not supported.");
        FolderTransfer.CheckPath(full);
        return full;
    }
    private static string SlotPath(string root, string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Length != 3 || parts.Any(p => p.Length == 0 || p == "." || p == ".." ||
            p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) || !Sarc.IsMatch(parts[2]))
            throw new IOException("Invalid SARC slot path: " + relative);
        var path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("SARC slot outside its save directory.");
        FolderTransfer.CheckPath(path);
        return path;
    }

    private static string Hash(string path)
    {
        // Include directories, filenames, lengths and contents; reject every reparse point.
        FolderTransfer.Measure(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var p in Tree(path).OrderBy(p => Path.GetRelativePath(path,p), Equal))
        {
            var attributes = File.GetAttributes(p);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked slot entry: " + p);
            var rel = Encoding.UTF8.GetBytes(Path.GetRelativePath(path,p).Replace('\\','/').ToUpperInvariant());
            hash.AppendData(BitConverter.GetBytes(rel.Length));
            hash.AppendData(rel);
            bool dir = (attributes & FileAttributes.Directory) != 0;
            hash.AppendData(new byte[] { dir ? (byte)1 : (byte)0 });
            if (dir) continue;
            using var input = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
            hash.AppendData(BitConverter.GetBytes(input.Length));
            var buffer = new byte[81920];
            int count;
            while ((count = input.Read(buffer)) > 0) hash.AppendData(buffer.AsSpan(0,count));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    private static IEnumerable<string> Tree(string root)
    {
        FolderTransfer.CheckPath(root);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var parent))
        {
            FolderTransfer.CheckPath(parent);
            foreach (var child in Directory.EnumerateFileSystemEntries(parent))
            {
                var attrs=File.GetAttributes(child);
                if ((attrs & FileAttributes.ReparsePoint)!=0) throw new IOException("Linked slot entry: " + child);
                if ((attrs & FileAttributes.Directory)!=0) pending.Push(child);
                yield return child;
            }
        }
    }
    private static void CopySlot(string source,string target)
    {
        FolderTransfer.CheckPath(source);
        FolderTransfer.CheckPath(target);
        Directory.CreateDirectory(target);
        foreach (var path in Tree(source))
        {
            var relative=Path.GetRelativePath(source,path);
            var destination=Path.GetFullPath(Path.Combine(target,relative));
            if (!destination.StartsWith(target+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Slot copy escaped staging directory.");
            var attrs=File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint)!=0) throw new IOException("Linked slot entry: " + path);
            if ((attrs & FileAttributes.Directory)!=0)
            {
                FolderTransfer.CheckPath(destination);
                Directory.CreateDirectory(destination);
                continue;
            }
            FolderTransfer.CheckPath(Path.GetDirectoryName(path)!);
            FolderTransfer.CheckPath(Path.GetDirectoryName(destination)!);
            using (var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using (var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk:true);
            }
            File.SetLastWriteTimeUtc(destination,File.GetLastWriteTimeUtc(path));
        }
    }
    private static string? ExistingHash(string path)
    {
        FolderTransfer.CheckPath(path);
        if (File.Exists(path)) throw new IOException("Unexpected file where a slot directory is expected: " + path);
        return Directory.Exists(path) ? Hash(path) : null;
    }
    private static Dictionary<string,Entry> Inventory(string root)
    {
        root = SafeRoot(root);
        if (!Directory.Exists(root)) throw new IOException("Save directory missing: " + root);
        var entries = new Dictionary<string,Entry>(Equal);
        var logical = new HashSet<string>(Equal);
        foreach (var user in Directory.EnumerateDirectories(root))
        {
            FolderTransfer.CheckPath(user);
            foreach (var profile in Directory.EnumerateDirectories(user))
            {
                FolderTransfer.CheckPath(profile);
                foreach (var slot in Directory.EnumerateDirectories(profile))
                {
                    var leaf = Path.GetFileName(slot);
                    if (!Sarc.IsMatch(leaf)) continue;
                    var relative = Path.GetRelativePath(root, slot);
                    var verified = SlotPath(root,relative);
                    var key = Path.Combine(Path.GetRelativePath(root,profile),leaf[..8]);
                    if (!logical.Add(key)) throw new IOException("Multiple containers for the same slot: " + key);
                    // A complete slot must contain at least one version and actual files.
                    FolderTransfer.Measure(verified);
                    if (!Directory.EnumerateDirectories(verified).Any(v =>
                        Regex.IsMatch(Path.GetFileName(v), @"^v[0-9]+$", RegexOptions.IgnoreCase)) ||
                        !Directory.EnumerateFiles(verified,"*",SearchOption.AllDirectories).Any())
                        throw new IOException("Incomplete SARC slot: " + verified);
                    entries.Add(relative,new Entry(verified,Hash(verified),key));
                }
            }
        }
        return entries;
    }
    private List<string> Roots(State state)
    {
        if (state.Members.Count < 2 || state.Members.Any(r => !Equal.Equals(r.Title,state.Title)) ||
            state.Members.Select(r => r.Id).Distinct(Equal).Count() != state.Members.Count)
            throw new IOException("Invalid portable synchronization group.");
        var center = SafeRoot(state.Central);
        var roots = new List<string> { SafeRoot(Data(state)) };
        foreach (var member in state.Members)
        {
            var path = SafeRoot(member.Folder);
            if (!Equal.Equals(Path.GetFileName(path),"saves") || Overlap(path,center) ||
                roots.Any(r => Overlap(path,r)))
                throw new IOException("Overlapping or invalid portable save directory: " + path);
            if (Directory.Exists(member.Original) || new DirectoryInfo(member.Original).LinkTarget != null)
                throw new IOException("Restore the old shared-save originals first: " + member.Original);
            roots.Add(path);
        }
        if (Overlap(center,SafeRoot(indexRoot))) throw new IOException("Choose shared saves outside the launcher record directory.");
        return roots;
    }

    internal SharedSaves.Status Describe(List<Runner> available, string fallback, bool scan)
    {
        var state = DisplayState();
        var members = state?.Members ?? [];
        var choices = new List<SharedSaves.Choice>();
        foreach (var r in members.Concat(available).DistinctBy(r=>r.Id,Equal).DistinctBy(r=>r.Folder,Equal))
        {
            string? problem = null;
            SaveScanner.SaveSummary? summary = null;
            try
            {
                SafeRoot(r.Folder);
                if (!Directory.Exists(r.Folder) || Directory.Exists(r.Original) || !available.Contains(r))
                    problem = "Native saves folder missing or changed; restore any old shared links first.";
                else if (state != null && !Equal.Equals(r.Title,state.Title)) problem = "Different game title.";
                else if (scan) { Inventory(r.Folder); summary = SaveScanner.Scan(r.Folder); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { problem = ex.Message; }
            choices.Add(new(r,state?.Enabled == true && members.Contains(r),members.Contains(r),summary,problem));
        }
        var folder = state == null ? SuggestedCentral(available,fallback) : Data(state);
        var slots = new List<Slot>();
        if (state != null && !Pending && Directory.Exists(folder))
        {
            Inventory(folder);
            slots = SaveScanner.ReadSlots(folder).Select(s=>new Slot(s,null)).ToList();
        }
        bool recovery = Pending || state?.Enabled == true &&
            (!Directory.Exists(folder) || choices.Any(c=>c.Included && c.Problem != null));
        return new SharedSaves.Status(state?.Enabled == true,recovery,folder,state?.Title,state?.StartedFrom,choices,slots);
    }

    internal void EnableLocked(List<Runner> members, Runner? source, string? center, string? legacySource, Action confirm)
    {
        if (Pending) throw new IOException("Finish the interrupted portable synchronization first.");
        var old = Read();
        if (old != null)
        {
            if (old.Enabled || members.Count != old.Members.Count || members.Except(old.Members).Any())
                throw new IOException("Resume the same portable group. Existing progress and backups are retained.");
            SyncCore(old with { Enabled=true }, null, confirm);
            return;
        }
        if (source == null || !members.Contains(source) || center == null)
            throw new IOException("Choose the initial save source and shared directory.");
        center = SafeRoot(center);
        if (Directory.Exists(center) && Directory.EnumerateFileSystemEntries(center).Any(p =>
            !Equal.Equals(p,Path.Combine(center,"saves")) || !Directory.Exists(p) ||
            Directory.EnumerateFileSystemEntries(p).Any()))
            throw new IOException("Choose a new or empty central directory; existing files will not be adopted: " + center);
        var initial = new State(true,center,source.Title,
            new Origin(source.Id,legacySource == null ? source.Name : "Retained legacy shared saves"),members,new(Equal));
        Roots(initial);
        var sourceFolder = legacySource ?? source.Folder;
        if (Inventory(sourceFolder).Count == 0) throw new IOException("The selected source has no complete SARC slots.");
        confirm();
        Directory.CreateDirectory(Data(initial));
        FolderTransfer.CheckPath(Data(initial));
        SyncCore(initial,sourceFolder,confirm);
    }

    internal void DisableLocked()
    {
        if (Pending) throw new IOException("Finish interrupted synchronization before turning it off.");
        if (Read() is { } state) Write(Index,state with { Enabled=false });
    }

    internal bool Protects(string path)
    {
        try
        {
            var state=DisplayState();
            if (state == null) return false;
            path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (Overlap(path,state.Central)) return true;
            return state.Members.Any(m=>Overlap(path,m.Folder+".portable-sync") || (state.Enabled || Pending) && Overlap(path,m.Folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        { return true; } // A damaged record must never allow an ordinary restore to overwrite its members.
    }

    internal bool IsMember(State state,string id,string? endpoint) =>
        state.Members.Any(r=>Equal.Equals(r.Id,id) && Equal.Equals(r.Folder,endpoint));
    internal void SyncLocked(Action confirm)
    {
        if (Pending) throw new IOException("Finish interrupted portable synchronization before playing.");
        if (Read() is { Enabled:true } state) SyncCore(state,null,confirm);
    }

    private void SyncCore(State state,string? initialSource,Action confirm)
    {
        var roots = Roots(state);
        var all = roots.Select(Inventory).ToList();
        var initial = initialSource == null ? null : Inventory(initialSource);
        var baseline = new Dictionary<string,string>(state.Baseline,Equal);
        var keys = all.SelectMany(x=>x.Keys).Concat(baseline.Keys).Concat(initial == null ? Enumerable.Empty<string>() : initial.Keys)
            .Distinct(Equal).ToList();
        var nonEmptyProfiles = all.Concat(initial == null ? Enumerable.Empty<Dictionary<string,Entry>>() : new[] { initial })
            .Where(m=>m.Count>0)
            .Select(m=>m.Keys.Select(k=>Path.GetDirectoryName(k)!).ToHashSet(Equal)).ToList();
        if (nonEmptyProfiles.Count>1 && nonEmptyProfiles.Skip(1).Any(p=>!p.SetEquals(nonEmptyProfiles[0])))
            throw new IOException("Native save profile paths differ. Synchronization cannot select the active profile safely. Keep each profile intact.");
        var logicalNames = new Dictionary<string,string>(Equal);
        foreach (var entry in all.SelectMany(x=>x).Concat(initial ?? new Dictionary<string,Entry>(Equal)))
        {
            if (logicalNames.TryGetValue(entry.Value.Logical,out var relative) && !Equal.Equals(relative,entry.Key))
                throw new IOException("Conflicting container names for the same slot; keep both and review: " + entry.Value.Logical);
            logicalNames[entry.Value.Logical] = entry.Key;
        }
        var changes = new List<Change>();
        var sources = new Dictionary<string,Entry>(Equal);
        var next = new Dictionary<string,string>(Equal);
        foreach (var key in keys)
        {
            var variants = all.Select(m=>m.GetValueOrDefault(key)).ToList();
            baseline.TryGetValue(key,out var before);
            Entry? winner = null;
            if (initial?.TryGetValue(key,out winner) != true)
            {
                if (before != null && variants.Any(v=>v == null))
                    throw new IOException("A synchronized slot was removed. No changes were applied. Review: " + key);
                var newer = variants.Where(v=>v != null && !Equal.Equals(v.Hash,before)).OfType<Entry>()
                    .DistinctBy(v=>v.Hash,Equal).ToList();
                if (newer.Count > 1) throw new IOException("Conflicting updates from different save directories. No changes were applied. Review: " + key +
                    "\n" + string.Join("\n",newer.Select(v=>v.Path)));
                winner = newer.FirstOrDefault() ?? variants.OfType<Entry>().FirstOrDefault();
            }
            if (winner == null) continue;
            next[key]=winner.Hash; sources[key]=winner;
            for (int i=0;i<roots.Count;i++)
                if (!Equal.Equals(variants[i]?.Hash,winner.Hash))
                    changes.Add(new(i,key,variants[i]?.Hash,winner.Hash,changes.Count));
        }
        var tx = new Transaction(Guid.NewGuid().ToString("N"),state with { Baseline=next },changes);
        // Stage every complete replacement before recording or moving any live slot.
        foreach (var c in changes)
        {
            var stage = WorkPath(roots[c.RootIndex],tx,c,"stage");
            var source = sources[c.Relative];
            FolderTransfer.CheckPath(source.Path);
            if (Hash(source.Path) != c.After) throw new IOException("Save changed while preparing synchronization.");
            Directory.CreateDirectory(Path.GetDirectoryName(stage)!);
            FolderTransfer.CheckPath(stage);
            if (Path.Exists(stage)) throw new IOException("Synchronization staging path already exists: " + stage);
            CopySlot(source.Path,stage);
            if (Hash(stage) != c.After || Hash(source.Path) != c.After)
                throw new IOException("Save changed while copying; original files were not replaced.");
        }
        confirm();
        // Compare the whole inventory again: external writers cannot silently race a staged copy.
        for (int i=0;i<roots.Count;i++)
        {
            var now = Inventory(roots[i]);
            if (now.Count != all[i].Count || now.Any(e=>!all[i].TryGetValue(e.Key,out var prior) || !Equal.Equals(prior.Hash,e.Value.Hash)))
                throw new IOException("A save changed during synchronization. Close all games and retry.");
        }
        Write(Journal,tx);
        FinishLocked(confirm);
    }

    private static string WorkPath(string root,Transaction tx,Change c,string kind)
    {
        if (!Guid.TryParseExact(tx.Id,"N",out _) || c.Number < 0 || kind is not ("stage" or "backup"))
            throw new IOException("Invalid portable synchronization journal.");
        var dir = root + ".portable-sync";
        var path = Path.Combine(dir,tx.Id,kind,c.Number.ToString("D6",System.Globalization.CultureInfo.InvariantCulture));
        FolderTransfer.CheckPath(path);
        return path;
    }
    internal void FinishLocked(Action confirm)
    {
        var tx = ReadFile<Transaction>(Journal);
        if (tx == null) return;
        var currentState=Read();
        if (currentState != null && (!Equal.Equals(currentState.Central,tx.Next.Central) ||
            !Equal.Equals(currentState.Title,tx.Next.Title) ||
            currentState.Members.Count!=tx.Next.Members.Count || currentState.Members.Except(tx.Next.Members).Any()))
            throw new IOException("The pending synchronization journal does not match the established group.");
        var roots = Roots(tx.Next);
        if (tx.Changes.Select(c=>c.Number).Distinct().Count()!=tx.Changes.Count ||
            tx.Changes.Select(c=>(c.RootIndex,c.Relative.ToUpperInvariant())).Distinct().Count()!=tx.Changes.Count)
            throw new IOException("Invalid duplicate synchronization journal entries.");
        foreach (var c in tx.Changes)
        {
            if (c.RootIndex<0 || c.RootIndex>=roots.Count ||
                !tx.Next.Baseline.TryGetValue(c.Relative,out var expected) || !Equal.Equals(c.After,expected))
                throw new IOException("Invalid portable synchronization journal.");
            var root=roots[c.RootIndex];
            var target=SlotPath(root,c.Relative);
            var stage=WorkPath(root,tx,c,"stage");
            var backup=WorkPath(root,tx,c,"backup");
            var live=ExistingHash(target);
            var saved=ExistingHash(backup);
            var staged=ExistingHash(stage);
            if (Equal.Equals(live,c.After) && Equal.Equals(saved,c.Before) && staged == null) continue;
            if (!Equal.Equals(staged,c.After)) throw new IOException("Cannot verify staged slot. Keep both copies: " + stage);
            confirm();
            if (live != null && Equal.Equals(live,c.Before) && saved == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                FolderTransfer.CheckPath(backup);
                if (!Equal.Equals(ExistingHash(target),c.Before)) throw new IOException("Live slot changed: " + target);
                Directory.Move(target,backup);
            }
            else if (live != null || !Equal.Equals(saved,c.Before))
                throw new IOException("Synchronization interrupted by a conflicting change. Keep all copies: " + target);
            if (!Equal.Equals(ExistingHash(backup),c.Before) || ExistingHash(target)!=null || Hash(stage)!=c.After)
                throw new IOException("Cannot verify backup or stage: " + target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            FolderTransfer.CheckPath(target);
            Directory.Move(stage,target);
            if (Hash(target)!=c.After) throw new IOException("New slot failed verification; original retained: " + backup);
        }
        confirm();
        foreach (var root in roots)
        {
            var current=Inventory(root);
            if (current.Count != tx.Next.Baseline.Count || current.Any(e=>!tx.Next.Baseline.TryGetValue(e.Key,out var v) || !Equal.Equals(v,e.Value.Hash)))
                throw new IOException("Portable save directories changed during synchronization. Originals retained; review the journal.");
        }
        if (tx.Changes.Count>0)
        {
            var receipts=Path.Combine(tx.Next.Central,"transactions");
            FolderTransfer.CheckPath(receipts);
            Directory.CreateDirectory(receipts);
            // Numbered same-volume backup directories remain outside each real saves root.
            // Persist this receipt so an original is identifiable even after journal cleanup.
            Write(Path.Combine(receipts,tx.Id+".json"),tx);
        }
        Write(Index,tx.Next);
        File.Delete(Journal);
    }
}
