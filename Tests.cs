using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Helium.Core;
using Helium.Custom;
using Microsoft.Win32;

namespace Helium;

/// <summary>Self-test. Registry work is redirected to a throwaway key and files to the given folder.</summary>
internal static class Tests
{
    public static int Run(string dir)
    {
        var log = new StringBuilder(); int bad = 0, n = 0;
        void Is(bool ok, string what) { n++; if (!ok) { bad++; log.AppendLine("ECHEC  " + what); } }
        void Throws(Action a, string what) { try { a(); Is(false, what); } catch (Exception e) when (e is InvalidDataException or ArgumentException or FormatException) { Is(true, what); } }
        Directory.CreateDirectory(dir);
        Settings.TestDir = Path.Combine(dir, "donnees");
        Reg.TestRoot = @"Software\HeliumTest-" + Guid.NewGuid().ToString("N");
        try
        {
            Is(Catalog.All.Select(t => t.Id).Distinct().Count() == Catalog.All.Count, "identifiants uniques");
            foreach (var s in new[] { "DiagTrack", "MapsBroker", "RetailDemo", "Spooler", "WSearch" }) Reg.Set(Scope.Machine, @"SYSTEM\CurrentControlSet\Services\" + s, "Start", 2, RegistryValueKind.DWord);
            Reg.Set(Scope.Machine, @"SYSTEM\CurrentControlSet\Services\WSearch", "DelayedAutostart", 1, RegistryValueKind.DWord);
            Reg.Set(Scope.Machine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", 1, RegistryValueKind.DWord);
            const string gpu = @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_10DE\1";
            Reg.Set(Scope.Machine, gpu, "ClassGUID", "{4d36e968-e325-11ce-bfc1-08002be10318}", RegistryValueKind.String);
            Reg.Create(Scope.Machine, gpu + @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties").Dispose();

            // every tweak, every variant: applied, seen as applied, undone to exactly the state before
            foreach (var t in Catalog.All)
                for (int v = 0; v < t.Variants.Length; v++)
                {
                    var before = Dump();
                    Engine.Apply(t, v);
                    Is(t.Current == v, $"{t.Id}[{v}] appliqué");
                    Is(Engine.HasBackup(t) && Engine.History(t.World).Any(h => h.Tweak == t) && Engine.History(t.World == World.Optimize ? World.Customize : World.Optimize).All(h => h.Tweak != t), $"{t.Id}[{v}] historique du bon côté");
                    Engine.Apply(t, v); // twice: the backup must still be the original
                    Engine.Revert(t);
                    Is(Dump() == before, $"{t.Id}[{v}] retour exact");
                }

            // values chosen by the person come back, not Windows' defaults
            var delay = Catalog.Find("perf.menudelay")!;
            Reg.Set(Scope.User, @"Control Panel\Desktop", "MenuShowDelay", "250", RegistryValueKind.String);
            Engine.Apply(delay); Engine.Revert(delay);
            Is(Reg.Get(Scope.User, @"Control Panel\Desktop", "MenuShowDelay") as string == "250", "valeur personnelle rendue");
            const string dx = @"Software\Microsoft\DirectX\UserGpuPreferences";
            Reg.Set(Scope.User, dx, "DirectXUserGlobalSettings", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;", RegistryValueKind.String);
            var win = Catalog.Find("game.windowed")!; Engine.Apply(win);
            Is(((string)Reg.Get(Scope.User, dx, "DirectXUserGlobalSettings")!).Contains("VRROptimizeEnable=1;"), "les autres réglages DirectX restent");
            Engine.Revert(win); Is(!win.IsOn, "SwapEffect rendu");
            var align = Catalog.Find("bar.align")!; Engine.Apply(align, 0); Engine.Apply(align, 1); Engine.Revert(align); Is(Reg.Get(Scope.User, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl") == null, "deux choix puis retour à l'origine");

            // graphics card interrupts already on thanks to the driver: shown, never switched off
            var msi = Catalog.Find("exp.msi")!; const string msiKey = gpu + @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
            Reg.Set(Scope.Machine, msiKey, "MSISupported", 1, RegistryValueKind.DWord); var bm = Dump();
            bool no = false; try { Engine.Revert(msi); } catch (InvalidOperationException) { no = true; }
            Is(msi.Locked && no && Dump() == bm, "carte graphique : réglage du pilote intouchable");
            Reg.Delete(Scope.Machine, msiKey, "MSISupported"); Engine.Apply(msi); Is(!msi.Locked && msi.IsOn, "carte graphique : annulable si Helium l'a posé"); Engine.Revert(msi);
            Is(Catalog.All.Where(t => t.AllOps.Any(o => o.NoDefault)).Select(t => t.Id).SequenceEqual(["game.mode", "exp.hvci", "exp.msi"]), "réglages sans valeur d'origine");

            // a second card installed later is saved before it is changed
            Engine.Apply(msi); const string gpu2 = @"SYSTEM\CurrentControlSet\Enum\PCI\VEN_10DE\2", msiKey2 = gpu2 + @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
            Reg.Set(Scope.Machine, gpu2, "ClassGUID", "{4d36e968-e325-11ce-bfc1-08002be10318}", RegistryValueKind.String); Reg.Set(Scope.Machine, msiKey2, "MSISupported", 0, RegistryValueKind.DWord);
            Is(!msi.IsOn, "deuxième carte graphique vue"); Engine.Apply(msi); Engine.Revert(msi);
            Is(Reg.Get(Scope.Machine, msiKey, "MSISupported") == null && Reg.Get(Scope.Machine, msiKey2, "MSISupported") is 0, "deux cartes graphiques : retour exact");
            Engine.Apply(msi); Reg.DeleteTree(Scope.Machine, gpu2); Engine.Revert(msi); Is(Reg.Open(Scope.Machine, gpu2) == null, "carte graphique retirée : rien n'est recréé");

            // cut off while saving: what was saved counts for nothing, and the next backup is whole
            var sug = Catalog.Find("priv.suggestions")!; var b2 = Dump(); const string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
            Reg.Set(Scope.User, cdm, "SoftLandingEnabled", 7, RegistryValueKind.DWord); var b3 = Dump();
            Reg.Set(Scope.User, @"Software\Helium\Backup\priv.suggestions", sug.AllOps.First().Key, "DWord:9", RegistryValueKind.String);
            Is(!Engine.HasBackup(sug), "sauvegarde coupée : ignorée"); Engine.Apply(sug); Engine.Revert(sug); Is(Dump() == b3, "sauvegarde coupée : retour exact"); Reg.DeleteTree(Scope.User, cdm);

            // undone twice, from two sessions: the second one changes nothing
            const string spool = @"SYSTEM\CurrentControlSet\Services\Spooler"; var sp = Catalog.Find("svc.spooler")!;
            Reg.Set(Scope.Machine, spool, "Start", 3, RegistryValueKind.DWord); Engine.Apply(sp); Engine.Revert(sp); Engine.Revert(sp);
            Is(Reg.Get(Scope.Machine, spool, "Start") is 3, "annulé deux fois : démarrage manuel gardé"); Reg.Set(Scope.Machine, spool, "Start", 2, RegistryValueKind.DWord);

            // memory integrity: absent is not off, and what Helium did not set stays
            var hv = Catalog.Find("exp.hvci")!; const string hvk = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
            Is(!hv.IsOn && !hv.Locked, "intégrité de la mémoire : absent n'est pas désactivé"); Engine.Revert(hv); Is(Reg.Get(Scope.Machine, hvk, "Enabled") == null, "intégrité de la mémoire : rien écrit");
            Reg.Set(Scope.Machine, hvk, "Enabled", 0, RegistryValueKind.DWord); Is(hv.Locked, "intégrité de la mémoire : déjà coupée sans Helium"); Reg.DeleteTree(Scope.Machine, hvk);

            // a stricter value is never loosened
            const string dc = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection"; var tel = Catalog.Find("priv.telemetry")!;
            Reg.Set(Scope.Machine, dc, "AllowTelemetry", 0, RegistryValueKind.DWord); Is(tel.IsOn, "télémétrie déjà à zéro"); Engine.Apply(tel); Is(Reg.Get(Scope.Machine, dc, "AllowTelemetry") is 0, "télémétrie : jamais remontée"); Engine.Revert(tel); Reg.DeleteTree(Scope.Machine, dc);

            // sticky keys in use stay in use, only the shortcut goes
            const string sk = @"Control Panel\Accessibility\StickyKeys"; var st = Catalog.Find("game.sticky")!;
            Reg.Set(Scope.User, sk, "Flags", "511", RegistryValueKind.String); Engine.Apply(st); Is(Reg.Get(Scope.User, sk, "Flags") as string == "507", "touches rémanentes gardées"); Engine.Revert(st); Is(Reg.Get(Scope.User, sk, "Flags") as string == "511", "touches rémanentes : retour exact"); Reg.DeleteTree(Scope.User, sk);

            // what was already in the key of the classic menu stays
            const string clsid = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}"; var cm = Catalog.Find("menu.classic")!;
            Reg.Set(Scope.User, clsid, "note", "x", RegistryValueKind.String); var b4 = Dump(); Engine.Apply(cm); Engine.Revert(cm); Is(Dump() == b4, "menu classique : le reste de la clé est gardé"); Reg.DeleteTree(Scope.User, clsid);
            Is(Worker.Alone(() => 5) == 5, "une session à la fois");
            Reg.DeleteTree(Scope.Machine, gpu2);

            // two accounts on one PC: each keeps its own backup, and one made by 0.4.0 still works
            var bing = Catalog.Find("priv.bing")!; var b1 = Dump(); var me = Reg.UserSid;
            Reg.UserSid = "S-1-A"; Engine.Apply(bing); var oneDone = Dump();
            Reg.UserSid = "S-1-B"; Reg.Delete(Scope.UserAdmin, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
            Is(!Engine.HasBackup(bing) && Engine.History(World.Optimize).All(x => x.Tweak != bing), "comptes : la sauvegarde d'un autre n'est pas la mienne");
            Engine.Apply(bing); Engine.Revert(bing); Is(Undo.Others(), "comptes : celle de l'autre reste");
            Reg.UserSid = "S-1-A"; Reg.Set(Scope.UserAdmin, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, RegistryValueKind.DWord);
            Is(Engine.HasBackup(bing), "comptes : la mienne est retrouvée"); Engine.Revert(bing); Is(!bing.IsOn && !Undo.Others(), "comptes : retour exact");
            Engine.Apply(bing); const string bk = @"Software\Helium\Backup\priv.bing";
            using (var from = Reg.Open(Scope.Machine, bk + "@S-1-A")) foreach (var v in from!.GetValueNames()) Reg.Set(Scope.Machine, bk, v, from.GetValue(v)!, RegistryValueKind.String);
            Reg.DeleteTree(Scope.Machine, bk + "@S-1-A"); Is(Engine.HasBackup(bing), "sauvegarde de la 0.4.0 reconnue"); Engine.Revert(bing); Is(!bing.IsOn && !Undo.Others(), "sauvegarde de la 0.4.0 rendue");
            Reg.UserSid = me;

            // measures: real differences told from noise
            List<long> Frames(double ms, int seconds) { var l = new List<long>(); for (double t = 0; t < seconds * 1000.0; t += ms) l.Add(1_000_000_000_000 + (long)(t * 10_000)); return l; }
            const long s0 = 1_000_000_000_000, s60 = s0 + 600_000_000; string Com(List<long> l) => Bench.Compute(l, s0, s60);
            var m60 = Bench.Parse(Com(Frames(10, 60)));
            Is(Math.Abs(m60.Low - 100) < 1 && m60.Slices.Count == 12 && m60.Slices.All(x => Math.Abs(x - 100) < 1), "mesure : 100 images par seconde");
            var hitch = Frames(10, 60); for (int i = 0; i < hitch.Count; i++) if (i >= 3000) hitch[i] += 2_000_000; // one freeze of 200 ms
            Is(Bench.Parse(Com(hitch)) is { Low: < 90, Hitches: 1 } && m60.Hitches == 0, "mesure : un à-coup fait baisser le 1 %, et il est compté");
            Is(Com(Frames(10, 5)) == "" && Com([]) == "", "mesure : trop courte refusée"); Is(Com(Frames(10, 40)) == "", "mesure : coupée en route, refusée");
            Is(Bench.Parse(Com([.. Frames(10, 70), .. Enumerable.Range(1, 500).Select(i => s0 - i * 1000L)])).Slices is { Count: 12 } sl && sl.All(x => Math.Abs(x - 100) < 1), "mesure : les images d'avant et d'après ne comptent pas");
            Is(FpsTrace.Busiest([new(1, 5), new(2, 5), new(3, 9), new(4, 5)], 0).SequenceEqual([1L, 2, 4]), "mesure : seulement la fenêtre principale du jeu");
            BenchRun Br(bool after, params double[] v) => new() { After = after, Slices = [.. v] };
            Is(Bench.Compare([Br(false, 100, 101, 99, 100)]) == null, "comparatif : un seul côté");
            Is(Bench.Compare([Br(false, 100, 101, 99, 100), Br(true, 110, 111, 109, 110)]) is { Real: false, Enough: false }, "comparatif : une seule mesure par côté ne suffit pas");
            Is(Bench.Compare([Br(false, 100, 101, 99, 100), Br(false, 101, 101, 100, 100), Br(true, 110, 111, 109, 110), Br(true, 110, 110, 109, 111)]) is { Real: true, Percent: > 9 and < 10.5 }, "comparatif : gain réel");
            Is(Bench.Compare([Br(false, 96, 96, 96), Br(false, 104, 104, 104), Br(true, 100, 100, 100), Br(true, 108, 108, 108)]) is { Real: false, Enough: true }, "comparatif : mesures trop différentes entre elles");
            Is(Bench.Compare([Br(false, 100, 101, 99, 100), Br(false, 100, 101, 99, 100), Br(true, 102, 101, 101, 102), Br(true, 102, 101, 101, 102)]) is { Real: false, Enough: true }, "comparatif : trop petit pour compter");
            Is(Bench.Compare([Br(false, 80, 120, 70, 130), Br(false, 80, 120, 70, 130), Br(true, 90, 130, 80, 140), Br(true, 90, 130, 80, 140)]) is { Real: false, Enough: true }, "comparatif : noyé dans les variations");
            string calls = ""; uint inFront = 7; int asked = 0;
            (uint pid, string result) Go(Func<uint> front) { calls = ""; return System.Threading.Tasks.Task.Run(() => Bench.Run((op, a) => { calls += op + a + " "; return System.Threading.Tasks.Task.FromResult(op == "benchend" ? "90|100" : ""); }, front, 1, default)).GetAwaiter().GetResult(); }
            Is(Go(() => inFront) == (7u, "90|100") && calls == "bench0 bench7 benchend ", "mesure : autorisation, puis jeu, puis fin");
            string? Fails(Func<uint> f) { try { Go(f); return null; } catch (InvalidOperationException e) { return e.Message; } }
            Is(Fails(() => ++asked > 20 ? 0u : 7u)?.StartsWith("Tu as quitté") == true, "mesure : jeu quitté"); Is(Fails(() => 0)?.StartsWith("Aucun jeu") == true, "mesure : aucun jeu");
            asked = 0; Is(Go(() => ++asked == 20 ? 0u : 7u).pid == 7, "mesure : un bref passage derrière ne l'annule pas");

            // a whole press of "Tout optimiser", undone later
            var two = new[] { Catalog.Find("priv.adid")!, Catalog.Find("perf.menudelay")! }; var b5 = Dump();
            foreach (var t in two) Engine.Apply(t);
            var batch = new Batch { When = DateTime.UtcNow, Ids = two.Select(t => t.Id).ToList() };
            Is(AllIn.Remaining(batch, Engine.History(World.Optimize)).Count == 2, "lot : tout est à annuler");
            Engine.Revert(two[0]); Is(AllIn.Remaining(batch, Engine.History(World.Optimize)).SequenceEqual([two[1]]), "lot : ce qui est déjà annulé n'y est plus");
            Is(AllIn.Remaining(new() { When = DateTime.UtcNow.AddHours(-1), Ids = batch.Ids }, Engine.History(World.Optimize)).Count == 0, "lot : un réglage remis plus tard n'en fait pas partie");
            Engine.Revert(two[1]); Is(Dump() == b5, "lot : retour exact");

            // profiles
            var ps = new Settings { GamePlan = "commun", CloseInGame = ["a.exe"], Profiles = new() { [@"C:\Jeu\X.exe"] = new() { Plan = "", Close = [] } } };
            Is(GameWatcher.ProfileFor(ps, @"c:\jeu\x.exe") is { Plan: "", Close.Count: 0 } && GameWatcher.ProfileFor(ps, @"C:\autre.exe") is { Plan: "commun", Close.Count: 1 }, "profil du jeu, sinon réglages communs");

            // graphics card of a game: the other choices of the line stay, and all of it comes back
            const string gp = @"Software\Microsoft\DirectX\UserGpuPreferences", g1 = @"C:\Jeu\A.exe", g2 = @"C:\Jeu\B.exe";
            Reg.Set(Scope.User, gp, g1, "AutoHDREnable=1;GpuPreference=1;", RegistryValueKind.String); var bg = Dump();
            GameGpu.Set(g1, true); GameGpu.Set(g2, true); Is(GameGpu.IsFast(g1) && GameGpu.IsFast(g2) && ((string)Reg.Get(Scope.User, gp, g1)!).Contains("AutoHDREnable=1;"), "carte graphique choisie");
            GameGpu.Set(g1, false); Is(!GameGpu.IsFast(g1), "carte graphique rendue à Windows"); GameGpu.Restore(); Is(Dump() == bg && !GameGpu.HasOrigin, "carte graphique : retour exact"); Reg.DeleteTree(Scope.User, gp);

            // memory: speed sold, read in the reference, and the table of the BIOS
            Is(Hardware.Sold("CMH32GX5M2E6000C36") == 6000 && Hardware.Sold("CMK16GX4M2B3200C16") == 3200 && Hardware.Sold("F5-6000J3636F16G") == 6000 && Hardware.Sold("KF432C16BB/8") == 3200 && Hardware.Sold("M471A1K43DB1-CWE") == 0 && Hardware.Sold("") == 0, "vitesse des barrettes");
            var bar = new byte[0x22]; bar[0] = 17; bar[1] = 0x22; BitConverter.GetBytes((ushort)16384).CopyTo(bar, 0x0C); BitConverter.GetBytes((ushort)4800).CopyTo(bar, 0x15); bar[0x1A] = 2; BitConverter.GetBytes((ushort)4400).CopyTo(bar, 0x20);
            var free = (byte[])bar.Clone(); free[0x0C] = free[0x0D] = 0;
            Is(Hardware.Sticks([1, 4, 0, 0, 0, 0, .. bar, .. "DIMM 1\0ABC \0\0"u8, .. free, .. "x\0\0"u8, 127, 4, 0, 0, 0, 0]).SequenceEqual([new MemoryStick(4800, 4400, "ABC", 16384)]), "barrettes lues dans le BIOS");
            Is(Hardware.Sticks([17, 200, 0]).Count == 0 && Hardware.Sticks([]).Count == 0, "table abîmée ignorée");

            // applications behind the game: a real process of our own, slowed then given back
            using (var slowed = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
                try
                {
                    var exe = Native.ProcessPath((uint)slowed.Id)!; System.Diagnostics.ProcessPriorityClass Pc() { slowed.Refresh(); return slowed.PriorityClass; }
                    slowed.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
                    Priorities.Lower([exe], exe); Is(Pc() == System.Diagnostics.ProcessPriorityClass.Normal, "priorité : jamais le jeu lui-même");
                    Priorities.Lower([exe], null); Is(Pc() == System.Diagnostics.ProcessPriorityClass.BelowNormal && Settings.Current.Slowed.Any(x => x.Pid == slowed.Id), "priorité baissée et notée");
                    Priorities.Lower([exe], null); Settings.Save(); Settings.Load(); Priorities.Restore(); Is(Pc() == System.Diagnostics.ProcessPriorityClass.Normal && Settings.Current.Slowed.Count == 0, "priorité rendue, même après un redémarrage de Helium");
                }
                finally { slowed.Kill(); }

            // a whole game in Power mode, on a pretend plan in force: the real one is never changed
            if (PowerPlans.Active() is { } mine && mine != BoostPlan.Id && !BoostPlan.OnBattery)
                try
                {
                    var st2 = Settings.Current; var other = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); st2.GamePlan = BoostPlan.Choice; PowerPlans.Fake = mine;
                    GameWatcher.BeginSession(@"C:\Jeu\x.exe"); Is(PowerPlans.Active() == BoostPlan.Id && st2.PlanToRestore == mine.ToString(), "Puissance mis en jeu, retour noté");
                    GameWatcher.BeginSession(@"C:\Jeu\y.exe"); Is(PowerPlans.Active() == BoostPlan.Id && st2.PlanToRestore == mine.ToString(), "deuxième jeu : même retour");
                    GameWatcher.EndSession(); Is(PowerPlans.Active() == mine && st2.PlanToRestore == "" && st2.PlanInGame == "", "fin du jeu : mode d'avant");
                    GameWatcher.BeginSession(@"C:\Jeu\x.exe"); PowerPlans.Fake = other; GameWatcher.EndSession(); Is(PowerPlans.Active() == other, "mode changé en plein jeu par la personne : gardé");
                    PowerPlans.Fake = mine; GameWatcher.BeginSession(@"C:\Jeu\x.exe"); Settings.Load(); GameWatcher.RestorePlan(); Is(PowerPlans.Active() == mine, "plantage en jeu : mode d'avant au lancement suivant");
                    Settings.Current.GamePlan = BoostPlan.Choice; GameWatcher.BeginSession(@"C:\Jeu\x.exe"); BoostPlan.Leave(); Is(PowerPlans.Active() == mine, "plantage puis désinstallation : mode d'avant");
                    Settings.Current.GamePlan = mine.ToString(); Settings.Current.PlanToRestore = Settings.Current.PlanInGame = ""; PowerPlans.Fake = other; GameWatcher.BeginSession(@"C:\Jeu\x.exe"); Is(PowerPlans.Active() == mine, "mode ordinaire choisi"); GameWatcher.EndSession(); Is(PowerPlans.Active() == other, "mode ordinaire rendu");
                    Is(!BoostPlan.Delete(), "aucun mode Helium laissé dans Windows");
                }
                finally { PowerPlans.Fake = null; Settings.Current.GamePlan = ""; BoostPlan.Delete(); }

            // theme tried for a few seconds
            foreach (var first in new[] { true, false })
            {
                if (!first) Themes.Apply(Themes.Builtin[1], false);
                var b6 = Dump(); var back = Themes.Remember(false); Themes.Apply(Themes.Builtin[3], false); Is(Dump() != b6, "essai : thème posé"); back(); Is(Dump() == b6, "essai : retour exact, premier thème=" + first);
            }
            Themes.RestoreOrigin();

            English(Is);
            Is(ServiceOp.Parse("2dr") == (2, true, true) && ServiceOp.Parse("2s") == (2, false, false) && ServiceOp.Parse("3r") == (3, false, true) && ServiceOp.Parse("2d") == (2, true, true) && ServiceOp.Parse("3") == (3, false, false), "état des services, anciennes sauvegardes comprises");
            Is(Native.ServiceRunning("RpcSs") == true && Native.ServiceRunning("helium-inexistant") == null, "lecture de l'état d'un service");
            Is(Dns.SameServers("1.1.1.1,1.0.0.1", ["1.1.1.1", "1.0.0.1"]) && Dns.SameServers("", []) && Dns.SameServers(null, []) && !Dns.SameServers("1.1.1.1", []) && Dns.SameServers("2606:4700:4700:0::1111", ["2606:4700:4700::1111"]), "comparaison des DNS");
            const string gone = "{00000000-AAAA-BBBB-CCCC-000000000000}", tcp = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + gone;
            Reg.Set(Scope.Machine, tcp, "NameServer", "1.1.1.1", RegistryValueKind.String); Reg.Set(Scope.Machine, @"Software\Helium\Dns", gone, "9.9.9.9|", RegistryValueKind.String);
            Is(Dns.Changed().SequenceEqual([gone]), "DNS à rendre, carte absente comprise"); Dns.Restore(gone); Is(Reg.Get(Scope.Machine, tcp, "NameServer") as string == "9.9.9.9" && Reg.Get(Scope.Machine, @"Software\Helium\Dns", gone) == null, "DNS d'une carte débranchée");
            bool again = false; try { Dns.Restore(gone); } catch (InvalidOperationException) { again = true; } Is(again && Reg.Get(Scope.Machine, tcp, "NameServer") as string == "9.9.9.9", "DNS rendu deux fois : rien n'est effacé");

            // kinds survive a snapshot
            foreach (var (val, kind) in new (object, RegistryValueKind)[] { (-5, RegistryValueKind.DWord), (1L << 40, RegistryValueKind.QWord), (new byte[] { 0, 255, 3 }, RegistryValueKind.Binary), (new[] { "a", "b" }, RegistryValueKind.MultiString), ("%SystemRoot%\\x:y", RegistryValueKind.ExpandString) })
            {
                Reg.Set(Scope.User, "T", "v", val, kind); var s = Reg.Snapshot(Scope.User, "T", "v"); Reg.Delete(Scope.User, "T", "v"); Reg.Restore(Scope.User, "T", "v", s);
                Is(Reg.Snapshot(Scope.User, "T", "v") == s, "instantané " + kind);
            }

            // cleaning: young files, links and folders outside stay
            var c = Path.Combine(dir, "clean"); if (Directory.Exists(c)) { Sys.Run("cmd.exe", $"/c rmdir \"{Path.Combine(c, "t", "lien")}\"", false); Directory.Delete(c, true); }
            Directory.CreateDirectory(Path.Combine(c, "t", "sub")); Directory.CreateDirectory(Path.Combine(c, "precieux"));
            string old = Path.Combine(c, "t", "sub", "old.tmp"), young = Path.Combine(c, "t", "new.tmp"), keep = Path.Combine(c, "precieux", "doc.txt"), held = Path.Combine(c, "t", "held.tmp");
            foreach (var f in new[] { old, young, keep, held }) File.WriteAllText(f, "12345");
            foreach (var f in new[] { old, keep, held }) { File.SetCreationTimeUtc(f, DateTime.UtcNow.AddDays(-9)); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-9)); }
            Sys.Run("cmd.exe", $"/c mklink /J \"{Path.Combine(c, "t", "lien")}\" \"{Path.Combine(c, "precieux")}\"", true);
            using (File.Open(held, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Is(Cleaner.Folder(Path.Combine(c, "t"), TimeSpan.FromDays(2), "*", false) == 10, "mesure");
                Is(Cleaner.Folder(Path.Combine(c, "t"), TimeSpan.FromDays(2), "*", true) == 5, "compte seulement ce qui est supprimé");
            }
            Is(!File.Exists(old) && File.Exists(young) && File.Exists(keep) && File.Exists(held), "nettoyage prudent");
            string link = Path.Combine(c, "t", "lien", "doc.txt"), rt = Native.RealPath(Path.Combine(c, "t"))!;
            Is(!Native.DeleteAt(link, rt + @"\lien\doc.txt") && File.Exists(keep), "dossier remplacé par un lien : rien n'est supprimé ailleurs");
            Is(!Native.DeleteAt(young, rt + @"\new.tmp", DateTime.UtcNow.AddDays(-2)) && File.Exists(young), "fichier neuf à la place de l'ancien : gardé");
            Is(Cleaner.Direct(Path.Combine(c, "t", "sub"), c) && !Cleaner.Direct(Path.Combine(c, "t", "lien"), c), "dossier derrière un lien : refusé");
            File.SetAttributes(young, FileAttributes.ReadOnly); Is(Native.DeleteAt(young, rt + @"\new.tmp") && !File.Exists(young), "fichier en lecture seule supprimé");
            Throws(() => Cleaner.CleanMachine("temp"), "l'assistant refuse un dossier utilisateur");
            Throws(() => StartupApps.SetMachine(@"run\..\x", "a", true), "l'assistant refuse un type inconnu");

            Is(StartupApps.ExeOf("\"C:\\A B\\x.exe\" --min") == "C:\\A B\\x.exe" && StartupApps.ExeOf("C:\\A B\\x.exe /s") == "C:\\A B\\x.exe", "chemin des commandes de démarrage");
            Is(GameWatcher.LooksLikeGame(@"D:\SteamLibrary\steamapps\common\Jeu\jeu.exe", false) && !GameWatcher.LooksLikeGame(@"C:\x\chrome.exe", true) && GameWatcher.LooksLikeGame(@"C:\x\inconnu.exe", true) && !GameWatcher.LooksLikeGame(@"C:\x\bloc.exe", false), "détection de jeu");
            Settings.Current.NotGames = [@"C:\x\Inconnu.exe"]; Is(!GameWatcher.LooksLikeGame(@"C:\x\inconnu.exe", true), "application exclue des jeux"); Settings.Current.NotGames = [];
            var gs = new HashSet<uint>(); var dead = new HashSet<uint>(); bool Tr(uint f) => GameWatcher.Track(gs, f, p => !dead.Contains(p));
            Is(!Tr(0) && !Tr(1) && !Tr(2) && !Tr(0), "deux jeux : une seule session"); dead.Add(2); Is(!Tr(1), "deux jeux : le premier continue"); dead.Add(1); Is(Tr(0), "deux jeux : fin avec le dernier"); dead.Clear(); Tr(1); dead.Add(1); Is(!Tr(2), "lanceur fermé quand le jeu arrive : la session continue");

            // frames: steady 100 fps with one 50 ms hitch
            var t0 = FpsTrace.Now - 20_000_000; var frames = Enumerable.Range(0, 300).Select(i => t0 - 30_000_000 + i * 100_000L + (i > 150 ? 400_000 : 0)).ToList();
            Is(FpsTrace.Compute(frames, FpsTrace.Now) is var r && r.StartsWith("100|") && int.Parse(r[4..]) < 60, "calcul des FPS : " + r);
            Is(FpsTrace.Compute([1], 2) == "" && FpsTrace.Compute(frames, FpsTrace.Now + 60_000_000) == "", "FPS sans image");

            // themes
            Is(Themes.Builtin.All(t => Hue.TryParse(t.Accent, out _) && t.Glow.Length == 3), "thèmes fournis valides");
            var tf = Path.Combine(dir, "t.helium"); Themes.Export(Themes.Builtin[2], tf); Is(Themes.Import(tf).Accent == Themes.Builtin[2].Accent, "export puis import");
            foreach (var junk in new[] { "{}x", "{\"Accent\":\"zzz\"}", "null", "{\"Glow\":[\"#000000\"]}", "{\"Glow\":null}" }) { File.WriteAllText(tf, junk); Throws(() => Themes.Import(tf), "thème refusé : " + junk); }
            var b0 = Dump(); Themes.Apply(Themes.Builtin[6], false); Is(Themes.Capture("x") is { Accent: "#B0543A", DarkApps: false }, "thème appliqué"); Themes.Apply(Themes.Builtin[0], false); Themes.RestoreOrigin(); Is(Dump() == b0, "apparence d'origine rendue");
            Is(Background.IsDark(new(23, 0), new(8, 0), new(19, 0)) && !Background.IsDark(new(12, 0), new(8, 0), new(19, 0)) && Background.IsDark(new(3, 0), new(8, 0), new(1, 0)) && !Background.IsDark(new(9, 0), new(8, 0), new(1, 0)), "horaires du mode sombre");

            // evening schedule: the person's own mode comes back, alone or mixed with a theme in any order
            b0 = Dump(); Background.SetSchedule(true); Is(Dump() != b0, "horaires actifs"); Background.SetSchedule(false); Is(Dump() == b0, "horaires coupés : mode d'origine rendu");
            Background.SetSchedule(true); Themes.Apply(Themes.Builtin[6], false); Themes.SetDark(true, true); Background.SetSchedule(false); Is(Themes.Capture("x") is { DarkApps: false, DarkSystem: false }, "horaires puis thème : le thème reste"); Themes.RestoreOrigin(); Is(Dump() == b0, "horaires puis thème : origine rendue");
            Themes.Apply(Themes.Builtin[0], false); Background.SetSchedule(true); Themes.RestoreOrigin(); Background.SetSchedule(false); Is(Dump() == b0, "thème puis horaires : origine rendue");

            // cursors and sounds
            var cd = Path.Combine(dir, "cur"); Directory.CreateDirectory(cd); foreach (var f in new[] { "Normal.cur", "UpArrow.cur", "Link.ani", "Text.cur", "Busy.ani" }) File.WriteAllText(Path.Combine(cd, f), "");
            var m = Cursors.Match(cd).Select(Path.GetFileName).ToArray(); Is(m[0] == "Normal.cur" && m[13] == "UpArrow.cur" && m[14] == "Link.ani" && m[5] == "Text.cur" && m[3] == "Busy.ani", "rôles des curseurs : " + string.Join(",", m));
            b0 = Dump(); Cursors.Apply("x", Cursors.Match(cd)); Is(Cursors.Current == "x", "curseurs appliqués"); Cursors.Restore(); Is(Dump() == b0, "curseurs rendus");
            Reg.Set(Scope.User, @"AppEvents\Schemes\Apps\.Default\Ding\.Current", "", "a.wav", RegistryValueKind.ExpandString); b0 = Dump(); Sounds.Apply(".None"); Is(Reg.Get(Scope.User, @"AppEvents\Schemes\Apps\.Default\Ding\.Current", "") as string == "", "sons coupés"); Sounds.Restore(); Is(Dump() == b0, "sons rendus");

            // one click: administrator work first, a refusal changes nothing, a failure does not stop the rest, and all of it comes back
            var rec = Catalog.All.Where(t => t is { World: World.Optimize, Recommended: true }).ToList();
            Is(rec.Count > 0 && rec.All(t => !t.Expert && t.Warning == null && !t.IsChoice), "tout optimiser : seulement des réglages sans risque");
            Is(Cleaner.Items.Where(i => i.Default).All(i => i.Id is "temp" or "wtemp" or "dumps"), "tout optimiser : ni mises à jour, ni corbeille, ni navigateurs, ni shaders");
            b0 = Dump(); var order = new List<bool>(); var steps = new List<int>();
            var plan = new AllIn.Plan(rec, Cleaner.Items.Where(i => i.Default).ToList(), 1);
            System.Threading.Tasks.Task Put(Tweak t) { order.Add(t.Admin); if (t.Id == "priv.adid") throw new InvalidOperationException("raté"); Engine.Apply(t); return System.Threading.Tasks.Task.CompletedTask; }
            var res = AllIn.Run(plan, Put, c => { order.Add(c.Admin); return System.Threading.Tasks.Task.FromResult(10L); }, (a, _, _) => steps.Add(a)).GetAwaiter().GetResult();
            Is(order.SequenceEqual(order.OrderByDescending(x => x)) && order[0], "tout optimiser : administrateur d'abord");
            Is(res.Done.Count == rec.Count - 1 && res.Errors.Count == 1 && res.Freed == 10 * plan.Clean.Count && rec.All(t => t.IsOn == (t.Id != "priv.adid")), "tout optimiser : un échec n'arrête pas le reste");
            Is(steps.SequenceEqual(Enumerable.Range(0, rec.Count + plan.Clean.Count + 1)), "tout optimiser : avancement complet");
            foreach (var t in res.Done) Engine.Revert(t);
            Is(Dump() == b0, "tout optimiser : tout s'annule");
            bool refused = false; try { AllIn.Run(plan, _ => throw new OperationCanceledException(), _ => throw new Exception("nettoyage malgré le refus"), (_, _, _) => { }).GetAwaiter().GetResult(); } catch (OperationCanceledException) { refused = true; }
            Is(refused && Dump() == b0, "tout optimiser : refus sans aucun changement");

            // leaving: everything comes back in one go, and only Helium's own keys disappear
            b0 = Dump();
            foreach (var t in Catalog.All) Engine.Apply(t, 0);
            Themes.Apply(Themes.Builtin[1], false); Cursors.Apply("x", Cursors.Match(cd)); Sounds.Apply(".None"); Background.SetSchedule(true);
            Is(Undo.All().Count == 0 && Dump() == b0, "tout annuler avant de désinstaller");

            // zones: equal gaps, inside the screen
            var work = new Native.RECT { Left = -1080, Top = 0, Right = 0, Bottom = 1872 };
            foreach (var l in Zones.Layouts)
            {
                Is(Math.Abs(l.Areas.Sum(a => a.Width * a.Height) - 1) < 1e-6, "zone pleine : " + l.Id);
                foreach (var a in l.Areas) { var p = Zones.Pixels(work, a, 10); Is(p.Left >= work.Left + 10 && p.Right <= work.Right - 10 && p.Top >= 10 && p.Bottom <= work.Bottom - 10 && p.Width > 0, "zone dans l'écran : " + l.Id); }
            }
            var h1 = Zones.Pixels(work, Zones.Layouts[0].Areas[0], 10); var h2 = Zones.Pixels(work, Zones.Layouts[0].Areas[1], 10); Is(h2.Left - h1.Right == 10, "écart entre zones");

            Updates(Is);

            var clash = 0; System.Threading.Tasks.Parallel.For(0, 200, i => { try { Settings.Current.GamesSeen = [.. Enumerable.Range(0, i % 9).Select(x => "jeu" + x)]; Settings.Save(); } catch { System.Threading.Interlocked.Increment(ref clash); } }); Is(clash == 0, "réglages enregistrés par plusieurs à la fois : " + clash);
            Settings.Current.ZoneGap = 22; Settings.Save(); Settings.Load(); Is(Settings.Current.ZoneGap == 22, "réglages relus");
            File.WriteAllText(Path.Combine(Settings.Dir, "settings.json"), "{cassé"); Settings.Load(); Is(Settings.Current.ZoneGap == 8 && File.Exists(Path.Combine(Settings.Dir, "settings.json.illisible")), "réglages illisibles conservés");
        }
        catch (Exception e) { bad++; log.AppendLine("ERREUR " + e); }
        finally { Registry.CurrentUser.DeleteSubKeyTree(Reg.TestRoot, false); Reg.TestRoot = null; }

        // read-only look at the real machine
        foreach (var t in Catalog.All) try { log.AppendLine($"{t.Id,-20} dispo={t.Available,-5} etat={t.Current}"); } catch (Exception e) { bad++; log.AppendLine($"ERREUR lecture {t.Id} {e.Message}"); }
        Monitor.Read(); System.Threading.Thread.Sleep(1200); log.AppendLine(Monitor.Read().ToString());
        log.AppendLine("alim: " + PowerPlans.Active() + " / " + string.Join(", ", PowerPlans.List().Select(p => p.name)));
        log.AppendLine("écrans: " + string.Join(" ; ", Hardware.Screens()) + "\nmémoire: " + string.Join(" ; ", Hardware.Memory()) + "\ncartes: " + string.Join(" ; ", Hardware.Cards()) + "\ndisque dur en C: " + Hardware.Spins(@"C:\x"));
        if (PowerPlans.Active() is { } cur)
        {
            log.AppendLine("limites: " + BoostPlan.Limits(cur) + " batterie: " + BoostPlan.OnBattery);
            // the plan is made and removed, never put in force
            if (cur != BoostPlan.Id) { Is(BoostPlan.Create(cur) && BoostPlan.Limits(BoostPlan.Id) == (false, false, false) && BoostPlan.Eagerness(BoostPlan.Id) is 0 or null, "mode Puissance créé sans limite"); Is(PowerPlans.List().All(p => p.id != BoostPlan.Id), "mode Puissance absent des choix"); Is(BoostPlan.Delete() && PowerPlans.Active() == cur, "mode Puissance retiré, mode en cours intact"); }
        }
        log.AppendLine($"{n} vérifications, {bad} échec(s)");
        File.WriteAllText(Path.Combine(dir, "resultat.txt"), log.ToString());
        return bad == 0 ? 0 : 1;
    }

    private static void English(Action<bool, string> Is)
    {
        var lines = Lang.Lines().ToList(); var fr = lines.Select(l => l.fr).ToHashSet();
        Is(fr.Count == lines.Count, "anglais : pas de doublon");
        static string Marks(string s) => string.Concat(System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var l in lines) Is(l.en != "" && Marks(l.fr) == Marks(l.en), "anglais : " + l.fr);
        var used = Catalog.All.SelectMany(t => new[] { t.Title, t.Text, t.Group, t.Warning ?? "" }.Concat(t.Variants.Select(v => v.Label)))
            .Concat(Catalog.Myths.SelectMany(m => new[] { m.Title, m.Why })).Concat(Cleaner.Items.SelectMany(i => new[] { i.Title, i.Text })).Concat(Dns.Providers.Select(p => p.Text))
            .Concat(Shell.OptPages.Concat(Shell.CusPages).Select(p => p.Name)).Concat(Themes.Builtin.Select(t => t.Name)).Concat(Zones.Layouts.Select(l => l.Name));
        foreach (var s in used.Where(s => s != "").Distinct()) Is(fr.Contains(s), "anglais manquant : " + s);
        try
        {
            Lang.Use("en");
            Is(Lang.T("12 réglages conseillés") == "12 recommended settings" && Lang.T("Nettoyage : 7.1 Go") == "Cleanup: 7.1 GB" && Lang.T("Écran 1 : 2560 × 1440, principal") == "Screen 1: 2560 × 1440, main", "anglais : valeurs reprises");
            Is(Lang.T("Mode Jeu de Windows : Réglage inconnu.") == "Windows Game Mode: Unknown setting.", "anglais : morceaux traduits aussi");
            Is(Lang.T("Papier") == "Paper" && Lang.T(Lang.Raw("Papier")) == "Papier" && Lang.T($"Thème {Lang.Raw("Papier")} appliqué.") is var mine && mine.Contains("Papier") && !mine.Contains('\u0001') && mine != $"Thème Papier appliqué.", "anglais : un nom choisi par la personne reste tel quel");
            Is(Lang.T(@"C:\Jeux\X.exe") == @"C:\Jeux\X.exe" && Cleaner.Size(7_600_000_000) == "7.1 Go", "anglais : le reste intact, point décimal");
            Is(Lang.Notes("## Français\nbonjour\n\n## English\nhello") == "hello" && Lang.Notes("seul") == "seul", "notes en anglais");
            Lang.Use("fr"); Is(Lang.T("Annuler") == "Annuler" && Lang.Notes("## Français\r\nbonjour\r\n\r\n## English\r\nhello") == "bonjour", "notes en français");
        }
        finally { Lang.Use("fr"); }
    }

    /// <summary>Plays GitHub on this PC: every answer the real one could give, good or bad.</summary>
    private static void Updates(Action<bool, string> Is)
    {
        var port = 0; System.Net.HttpListener web = null!;
        for (int i = 0; i < 20; i++) { port = Random.Shared.Next(20000, 60000); web = new(); web.Prefixes.Add($"http://localhost:{port}/"); try { web.Start(); break; } catch (System.Net.HttpListenerException) { } }
        var file = new byte[300_000]; new Random(1).NextBytes(file); var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)).ToLowerInvariant();
        string root = $"http://localhost:{port}/", json = ""; int code = 200; var sent = file;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            while (web.IsListening)
                try
                {
                    var c = await web.GetContextAsync(); var body = c.Request.Url!.AbsolutePath == "/api" ? Encoding.UTF8.GetBytes(json) : sent;
                    c.Response.StatusCode = c.Request.Url.AbsolutePath == "/api" ? code : 200; await c.Response.OutputStream.WriteAsync(body); c.Response.Close();
                }
                catch (Exception e) when (e is System.Net.HttpListenerException or ObjectDisposedException) { }
        });
        string Rel(string tag, string url, string digest, string name = Updater.Asset) => $"{{\"tag_name\":\"{tag}\",\"body\":\"notes\",\"assets\":[{{\"name\":\"{name}\",\"size\":{file.Length},\"browser_download_url\":\"{url}\",\"digest\":{digest}}}]}}";
        Update? Ask(string j, int c = 200) { json = j; code = c; return System.Threading.Tasks.Task.Run(() => Updater.Latest(root + "api", root + "files/", default)).GetAwaiter().GetResult(); }
        string good = root + "files/v99.1.0/x.exe", sum = $"\"sha256:{hash}\""; var cur = Updater.Current;
        var u = Ask(Rel("v99.1.0", good, sum)); Is(u is { Notes: "notes" } && u.Version == new Version(99, 1, 0), "nouvelle version vue");
        Is(Ask(Rel("v" + cur, good, sum)) == null && Ask(Rel("v0.0.1", good, sum)) == null, "version égale ou plus ancienne ignorée");
        Is(Ask("{}", 404) == null, "aucune version publiée");
        Is(Ask(Rel("v99.1.0", good, "null")) == null, "sans empreinte : ignorée");
        Is(Ask(Rel("v99.1.0", "https://ailleurs.example/x.exe", sum)) == null, "adresse étrangère : ignorée");
        Is(Ask(Rel("v99.1.0", good, sum, "autre.exe")) == null, "sans installeur : ignorée");
        foreach (var j in new[] { "<html>", "[]", "{\"tag_name\":5}" }) { bool ok = false; try { Ask(j); } catch (InvalidDataException) { ok = true; } Is(ok, "réponse illisible : " + j); }
        string? Get(byte[] data) { sent = data; try { using var f = System.Threading.Tasks.Task.Run(() => Updater.Download(u!, _ => { })).GetAwaiter().GetResult(); bool locked = false; try { File.WriteAllText(f.Name, "x"); } catch (IOException) { locked = true; } return locked ? f.Name : "modifiable"; } catch (InvalidDataException) { return null; } }
        var maj = Path.Combine(Settings.Dir, "maj"); int had = Directory.Exists(maj) ? Directory.GetFiles(maj).Length : 0; // the folder may come from an earlier run
        Is(Get(file) is { } p && File.Exists(p) && File.ReadAllBytes(p).AsSpan().SequenceEqual(file), "téléchargement vérifié et verrouillé");
        var bad = (byte[])file.Clone(); bad[1234] ^= 1;
        Is(Get(bad) == null && Get(file[..1000]) == null && Get([.. file, 1]) == null, "fichier modifié, tronqué ou trop long refusé");
        Is(Directory.GetFiles(maj).Length == had + 1, "aucun fichier refusé ne traîne");
        web.Close();
    }

    /// <summary>All values under the test key. Keys left empty do not count: Windows treats them as absent.</summary>
    private static string Dump()
    {
        var l = new List<string>();
        void Walk(RegistryKey k, string p) { foreach (var v in k.GetValueNames()) l.Add($"{p}|{v}|{k.GetValueKind(v)}|{(k.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is byte[] b ? Convert.ToHexString(b) : k.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames))}"); foreach (var s in k.GetSubKeyNames()) { using var c = k.OpenSubKey(s)!; Walk(c, p + "\\" + s); } }
        using var r = Registry.CurrentUser.OpenSubKey(Reg.TestRoot!); if (r != null) Walk(r, "");
        l.Sort(StringComparer.Ordinal); return string.Join('\n', l);
    }
}
