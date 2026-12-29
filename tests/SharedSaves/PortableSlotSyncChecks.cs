// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;
using Runner = AmericasLauncher.Services.SharedSaves.Runner;

internal static class PortableSlotSyncChecks
{
    private static void Check(bool value,string message)
    {
        if (!value) throw new Exception(message);
        Console.WriteLine("Passed portable sync: "+message);
    }
    private static void Block(Action action,string message)
    {
        try { action(); }
        catch (IOException) { Console.WriteLine("Blocked portable sync: "+message); return; }
        throw new Exception("Unsafe portable sync allowed: "+message);
    }
    private static string Put(string root,string slot,string value)
    {
        string version=Path.Combine(root,"user","profile",slot,"v1");
        Directory.CreateDirectory(version);
        string file=Path.Combine(version,"0");
        File.WriteAllText(file,value);
        return file;
    }
    internal static void Run()
    {
        var temp=Directory.CreateTempSubdirectory("portable-slot-sync-checks-");
        try
        {
            string a=Path.Combine(temp.FullName,"A","data","7952987A","saves");
            string b=Path.Combine(temp.FullName,"B","data","7952987A","saves");
            string center=Path.Combine(temp.FullName,"shared-saves");
            var one=new Runner("external:"+Path.Combine(temp.FullName,"A"),"Tequila",a);
            var two=new Runner("external:"+Path.Combine(temp.FullName,"B"),"B",b);
            var sync=new PortableSlotSync(Path.Combine(temp.FullName,"record"));
            string first=Put(a,"SARC0000~abc","source");
            string second=Put(b,"SARC0000~abc","private-old");
            string extra=Put(b,"SARC0001~def","extra");
            var aSettings=Path.Combine(a,"user","profile","settings.ini");
            var bSettings=Path.Combine(b,"user","profile","settings.ini");
            File.WriteAllText(aSettings,"a-only"); File.WriteAllText(bSettings,"b-only");
            var player=Path.Combine(b,"user","profile","Player","v1");
            var profileSettings=Path.Combine(b,"user","profile","SettingsProfileSettings","v1");
            Directory.CreateDirectory(player); Directory.CreateDirectory(profileSettings);
            File.WriteAllText(Path.Combine(player,"0"),"native player");
            File.WriteAllText(Path.Combine(profileSettings,"0"),"native settings");
            using (sync.Acquire())
                sync.EnableLocked([one,two],one,center,null,()=>{});
            var state=sync.Read()!;
            string shared=Path.Combine(sync.Data(state),"user","profile","SARC0000~abc","v1","0");
            Check(File.ReadAllText(second)=="source" && File.ReadAllText(shared)=="source","initial chosen source");
            Check(File.ReadAllText(extra)=="extra" && File.Exists(Path.Combine(a,"user","profile","SARC0001~def","v1","0")),"extra slots preserved and synchronized");
            Check(File.ReadAllText(aSettings)=="a-only" && File.ReadAllText(bSettings)=="b-only","native non-SARC files untouched");
            Check(File.ReadAllText(Path.Combine(player,"0"))=="native player" &&
                File.ReadAllText(Path.Combine(profileSettings,"0"))=="native settings","Player and SettingsProfileSettings untouched");
            Check(new DirectoryInfo(a).LinkTarget==null && new DirectoryInfo(b).LinkTarget==null,"real native save directories");
            Check(Directory.EnumerateFiles(b+".portable-sync","0",SearchOption.AllDirectories).Any(p=>File.ReadAllText(p)=="private-old"),"initial overwritten slot retained");
            File.WriteAllText(first,"new");
            int confirms=0;
            using (sync.Acquire())
                Block(()=>sync.SyncLocked(()=>{ if(sync.Pending && ++confirms==2) throw new IOException("simulated interrupted commit"); }),"interruption during publication");
            Check(sync.Pending,"recovery journal remains");
            using (sync.Acquire()) sync.FinishLocked(()=>{});
            Check(!sync.Pending && File.ReadAllText(second)=="new" && File.ReadAllText(shared)=="new","recovery completes whole verified slots");
            File.WriteAllText(first,"identical"); File.WriteAllText(second,"identical");
            using (sync.Acquire()) sync.SyncLocked(()=>{});
            Check(File.ReadAllText(shared)=="identical","identical independent edits converge");
            File.WriteAllText(first,"branch-a"); File.WriteAllText(second,"branch-b");
            using (sync.Acquire()) Block(()=>sync.SyncLocked(()=>{}),"divergent edits");
            Check(File.ReadAllText(first)=="branch-a" && File.ReadAllText(second)=="branch-b" && File.ReadAllText(shared)=="identical","conflicts change no slots");
            using (sync.Acquire()) sync.DisableLocked();
            Check(sync.Read() is { Enabled:false } && File.ReadAllText(first)=="branch-a","disable retains private progress");
            string linked=Path.Combine(temp.FullName,"C","data","7952987A","saves");
            Directory.CreateDirectory(Path.GetDirectoryName(linked)!);
            SaveJunction.Create(linked,a);
            try
            {
                var unsafeSync=new PortableSlotSync(Path.Combine(temp.FullName,"linked-record"));
                var c=new Runner("external:"+Path.Combine(temp.FullName,"C"),"C",linked);
                using (unsafeSync.Acquire())
                    Block(()=>unsafeSync.EnableLocked([one,c],one,Path.Combine(temp.FullName,"other-center"),null,()=>{}),"native junction refused");
                Check(File.ReadAllText(first)=="branch-a","rejected linked source untouched");
            }
            finally { SaveJunction.Remove(linked,a); }
        }
        finally { temp.Delete(recursive:true); }
    }
}
