using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    public partial class VintageDoctorSystem
    {
        ICoreServerAPI sapi;
        IServerNetworkChannel serverChannel;
        /// <summary>Players whose game has the doctor too (it says hello when it joins), so /doctor can open their window.</summary>
        readonly HashSet<string> clientsWithDoctor = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>What the check-up found right after start-up, for the log line and the note to admins.</summary>
        public int StartupProblems { get; private set; } = -1;
        public int StartupWarnings { get; private set; }
        string profileAsker, netAsker, landAsker;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            this.api = api;
            IsDedicated = api.Server.IsDedicated;
            serverChannel = api.Network.GetChannel(Channel);
            serverChannel.SetMessageHandler<DoctorRequestPacket>(OnRequest);
            BeginSession();
            OpenLoads();
            long loadTick = 0;
            loadTick = api.Event.RegisterGameTickListener(_ => { api.Event.UnregisterGameTickListener(loadTick); ServerLoaded(); }, 1);
            Net = new NetWatch(api);
            Piles = new PileWatch(api, Snapshot);
            api.Event.RegisterGameTickListener(_ => Piles.Look(), 60000);
            api.Event.RegisterGameTickListener(_ => { Ticks.Tick(); MemoryTrend.Tick(); if (Profile.Running) Profile.Tick(); if (Net.Running) Net.Tick(); }, 1);
            api.Event.RegisterGameTickListener(_ => Net.Sample(), 1000);
            Leak = new LeakWatch(api, Snapshot);
            bool sickTest = false;
            if (Config.SelfTestOnStart)
            {
                // The test run can't wait half an hour: it samples twice a second. Its sick server judges six seconds.
                Leak.IntervalMs = 500;
                sickTest = System.IO.File.Exists(System.IO.Path.Combine(GamePaths.ModConfig, SickMarker));
                if (sickTest) Leak.WindowMinutes = 0.1;
            }
            api.Event.RegisterGameTickListener(_ => Leak.Tick(), Config.SelfTestOnStart ? 250 : 5000);
            Profile.OnFinished = _ => OnProfileFinished();
            Net.OnFinished = _ => OnNetFinished();
            Land = new LandWatch { OnFinished = OnLandFinished };
            Places = new PlaceWatch();
            Profile.OnStarted = () => Places.Start(api);
            Profile.OnStopped = () => Places.Stop();
            SavedLand = new SavedLand(api, DimensionClaims, () => DimensionUse.Silent(api, DimensionClaims()));
            Backups = new BackupLook(api, () => SavedLand.SaveFile);
            LeftBlocks = new LeftBlocks(api);
            ModBlocks = new LeftBlocks(api);
            Next = new NextGame(DataFolder);
            Freezes = new FreezeWatch(api, DataFolder, Snapshot);
            if (Config.SelfTestOnStart) Freezes.LeastNow = 2;
            api.Event.RegisterGameTickListener(_ => Freezes.Beat(), 1);
            // What is loaded where is looked at once a minute: a dimension something uses is never taken for left over.
            api.Event.RegisterGameTickListener(_ => DimensionUse.InUse(api, true), 60000);
            if (Config.GuardLight) LightGuard.Start(api);
            RegisterCommand(api);
            api.Event.PlayerDisconnect += p => { lock (gate) { clientsWithDoctor.Remove(p.PlayerUID); playersTabs.Remove(p.PlayerUID); } playingSince.Remove(p.PlayerUID); };
            api.Event.PlayerNowPlaying += OnPlayerNowPlaying;
            api.Event.PlayerNowPlaying += p => playingSince[p.PlayerUID] = sapi.World.ElapsedMilliseconds;
            // Errors thrown while the game runs, said in chat as they turn up (1.13.0).
            Live = new LiveLog(Evidence.LogFile(EnumAppSide.Server));
            api.Event.RegisterGameTickListener(_ => PollLiveLog(), 5000);
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                // A few seconds in, so the log holds the whole start-up.
                api.Event.RegisterCallback(_ => StartupScan(), sickTest ? 15000 : 4000);
                RememberSaveSizes();
                try { SearchInWorld(); } catch (Exception e) { sapi.Logger.Error("[vintagedoctor] The search for a bad mod: {0}", e); }
                // (what the start itself holds up isn't meant)
                api.Event.RegisterCallback(_ => Freezes.Start(), Config.SelfTestOnStart ? 1000 : 60000);
                // Once things have settled down, on a thread of its own. A very large save is only gone through when somebody asks.
                if (!Config.SelfTestOnStart) api.Event.RegisterCallback(_ => Backups.Start(false), 150000);
                if (!Config.SelfTestOnStart) api.Event.RegisterGameTickListener(_ => Backups.Start(false), 6 * 3600 * 1000);
                if (!Config.SelfTestOnStart) api.Event.RegisterCallback(_ => { if (SavedLand.SaveSize < 6L * 1024 * 1024 * 1024) SavedLand.StartCount(); }, 90000);
            });
        }

        /// <summary>A file in the ModConfig folder of the test run's sick server (tools/ci_sick_server.py).</summary>
        internal const string SickMarker = "doctor-sick-server.marker";

        void StartupScan()
        {
            if (!Config.ScanAtStartup && !Config.SelfTestOnStart) return;
            WithEvidence(true, ev =>
            {
                try
                {
                    long began = LoadClocks.Clock();
                    DoctorReport r = BuildPage(ev, null, "en", Pages.Overview, "");
                    StartupProblems = r.Problems;
                    StartupWarnings = r.Warnings;
                    SaveText("startup-checkup.txt", CheckUp(r, ev, null, "en").PlainText(sapi.World));
                    LoadClocks.Mine(true, "VintageDoctorSystem, check-up after start-up", began);
                    sapi.Logger.VerboseDebug("[vintagedoctor] The server stood still for {0} ms for the check-up after start-up", (LoadClocks.Clock() - began) * 1000 / System.Diagnostics.Stopwatch.Frequency);
                    if (Config.ScanAtStartup)
                    {
                        if (StartupProblems + StartupWarnings == 0) sapi.Logger.Notification("[vintagedoctor] Check-up after start-up: nothing wrong ({0} ms to read the logs and folders).", ev.ReadMilliseconds);
                        else sapi.Logger.Notification("[vintagedoctor] Check-up after start-up: {0} problem(s), {1} warning(s). Type /doctor to see them.", StartupProblems, StartupWarnings);
                    }
                }
                catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] The check-up after start-up failed: {0}", e); }
            });
        }

        /// <summary>How big what mods keep in this world's save was, the last times it was opened and now.</summary>
        public List<SaveData.Session> SaveSessions { get; private set; } = new List<SaveData.Session>();

        void RememberSaveSizes()
        {
            // The names and sizes on the main thread are a matter of microseconds; whose they are comes with the check-up.
            ModSnapshot snap = Snapshot();
            Task.Run(() =>
            {
                try
                {
                    List<SaveEntry> entries = SaveData.Entries(sapi, snap);
                    if (entries == null) return;
                    string file = System.IO.Path.Combine(DataFolder, "save-sizes.json"), world = sapi.World.SavegameIdentifier;
                    SaveData.History h = SaveData.History.Load(file);
                    h.Add(world, entries, DateTime.Now);
                    h.Save(file);
                    SaveSessions = h.Of(world);
                }
                catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] Could not note how much mods keep in the save: {0}", e.Message); }
            });
        }

        /// <summary>The creative tabs as each player's game last said it has them.</summary>
        readonly Dictionary<string, TabPrint> playersTabs = new Dictionary<string, TabPrint>(StringComparer.Ordinal);

        public TabPrint TabsOf(IPlayer player)
        {
            if (player?.PlayerUID == null) return null;
            lock (gate) return playersTabs.TryGetValue(player.PlayerUID, out TabPrint t) ? t : null;
        }

        bool MaySeeServer(IServerPlayer player) => player != null && player.HasPrivilege(Config.ServerReportPrivilege);

        // ---------------------------------------------------------------- errors while the game runs

        /// <summary>The server's log as it grows: each new kind of exception in it (see <see cref="LiveLog"/>).</summary>
        public LiveLog Live { get; private set; }
        bool livePolling;
        /// <summary>By player: how many of <see cref="Live"/>'s errors they were told of, how many chat lines that took, and when they came into the game.</summary>
        readonly Dictionary<string, int> liveTold = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, int> liveNotices = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, long> playingSince = new Dictionary<string, long>(StringComparer.Ordinal);
        /// <summary>A player who has just come in is told nine seconds later, below the lines of joining.</summary>
        const int TellAfterMs = 9000;

        /// <summary>Every five seconds: what the log gained is read off the main thread, then admins are told of what is new to them.</summary>
        void PollLiveLog()
        {
            if (!Config.TellOfErrors || livePolling || Live == null) return;
            livePolling = true;
            ModSnapshot snap = Snapshot();
            Task.Run(() =>
            {
                try
                {
                    // Whose code a trace is in (the same index the check-up uses; made once).
                    try { snap?.IndexTypes(); } catch { }
                    Live.Poll(snap, Known, Config, EnumAppSide.Server);
                }
                catch { }
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    livePolling = false;
                    try { TellOfErrors(); }
                    catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] Could not tell of a new error: {0}", e.Message); }
                }, "vintagedoctor-live");
            });
        }

        /// <summary>
        /// Tells each admin who is in the game of the errors they haven't heard of: one chat line, however many are
        /// new, and at most <see cref="LiveLog.MostNotices"/> lines a session. Somebody who joins later hears of what
        /// happened before they came, once.
        /// </summary>
        void TellOfErrors()
        {
            int count = Live?.Count ?? 0;
            if (count == 0 || !Config.TellOfErrors) return;
            foreach (IPlayer online in sapi.World.AllOnlinePlayers)
            {
                if (!(online is IServerPlayer player) || player.ConnectionState != EnumClientState.Playing || !MaySeeServer(player)) continue;
                string uid = player.PlayerUID;
                if (!playingSince.TryGetValue(uid, out long since) || sapi.World.ElapsedMilliseconds - since < TellAfterMs) continue;
                liveTold.TryGetValue(uid, out int told);
                if (told >= count) continue;
                liveTold[uid] = count;
                liveNotices.TryGetValue(uid, out int notices);
                if (notices >= LiveLog.MostNotices) continue;
                liveNotices[uid] = notices + 1;
                string text = LiveLog.Notice(Live.From(told), player.LanguageCode, ModNameOf, notices + 1 >= LiveLog.MostNotices);
                if (text != null) player.SendMessage(GlobalConstants.GeneralChatGroup, ChatSafe(text), EnumChatType.Notification);
            }
        }

        /// <summary>A mod's name as players know it; its id when the game has no such mod.</summary>
        string ModNameOf(string id)
        {
            try { return Snapshot()?.Get(id)?.Name ?? id; }
            catch { return id; }
        }

        void OnPlayerNowPlaying(IServerPlayer player)
        {
            if (!Config.TellAdminsOnJoin || !MaySeeServer(player)) return;
            sapi.Event.RegisterCallback(_ =>
            {
                try
                {
                    if (player.ConnectionState != EnumClientState.Playing) return;
                    string lang = player.LanguageCode;
                    var parts = new List<string>();
                    if (NewCrashThisSession) parts.Add(Lang.GetL(lang, "vintagedoctor:join-crash"));
                    else if (PreviousUnclean) parts.Add(Lang.GetL(lang, "vintagedoctor:join-unclean"));
                    if (StartupProblems > 0) parts.Add(Lang.GetL(lang, "vintagedoctor:join-problems", StartupProblems, StartupWarnings));
                    if (parts.Count == 0) return;
                    player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(lang, "vintagedoctor:join-prefix") + " " + string.Join(" ", parts) + " " + Lang.GetL(lang, "vintagedoctor:join-how"), EnumChatType.Notification);
                }
                catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] Could not tell {0} about the check-up: {1}", player?.PlayerName, e.Message); }
            }, 9000);
        }

        // ---------------------------------------------------------------- requests from players' windows

        /// <summary>Whether a player's game has the doctor too (it said hello, or asked for a page): its window shows that game's half next to the server's.</summary>
        public bool HasDoctor(IPlayer player)
        {
            if (player?.PlayerUID == null) return false;
            lock (gate) return clientsWithDoctor.Contains(player.PlayerUID);
        }

        void OnRequest(IServerPlayer player, DoctorRequestPacket p)
        {
            if (p == null || player == null) return;
            try
            {
                if (p.Topic == "hello") { lock (gate) clientsWithDoctor.Add(player.PlayerUID); return; }
                lock (gate) clientsWithDoctor.Add(player.PlayerUID);
                if (!MaySeeServer(player))
                {
                    serverChannel.SendPacket(new DoctorReportPacket { Id = p.Id, Denied = true, Key = (p.Topic ?? "") + "|" + (p.Arg ?? ""), ServerVersion = DoctorVersion }, player);
                    return;
                }
                if (p.Tabs != null) lock (gate) playersTabs[player.PlayerUID] = p.Tabs;
                ItemStack held = null;
                if (p.HeldStack != null && p.HeldStack.Length > 0)
                {
                    try { held = new ItemStack(p.HeldStack); if (!held.ResolveBlockOrItem(sapi.World)) held = null; } catch { held = null; }
                }
                held ??= player.InventoryManager?.ActiveHotbarSlot?.Itemstack;
                BlockPos looked = p.HasLookedAt ? new BlockPos(p.LookedAtX, p.LookedAtY, p.LookedAtZ, p.LookedAtDim) : null;
                string lang = player.LanguageCode;
                bool hasFix = !string.IsNullOrEmpty(p.FixId);
                ITreeAttribute facts = FactsFromBytes(p.ClientFacts);

                // A mod that needs time for its page or its fix: the player's window is told to keep waiting.
                void Working(int seconds)
                {
                    try { serverChannel.SendPacket(new DoctorReportPacket { Id = p.Id, Working = true, WaitSeconds = seconds, Key = (p.Topic ?? "") + "|" + (p.Arg ?? ""), ServerVersion = DoctorVersion }, player); }
                    catch { }
                }

                void Answer(Evidence ev, string outcome)
                {
                    string label = Lang.GetL(lang, p.SameProcess ? "vintagedoctor:side-world" : "vintagedoctor:side-server");
                    BuildPageThen(ev, player, lang, p.Topic, p.Arg, held, looked, p.SameProcess, label, facts, p.ClientHasTopic, r =>
                    {
                        if (player.ConnectionState != EnumClientState.Playing) return;
                        r.File = SaveText("last-report-server.txt", r.PlainText(sapi.World));
                        var topics = AllTopics();
                        // The player's game may not have a mod that has a page here: it gets the mod's name for the section's heading.
                        if (r.SectionTitles.Count > 0)
                        {
                            foreach (var t in topics)
                            {
                                ModEntry owner = ev.Mods.Get(t.ModId);
                                if (owner != null && !r.SectionTitles.ContainsKey(owner.Id)) r.SectionTitles[owner.Id] = string.IsNullOrEmpty(owner.Version) ? owner.Name : owner.Name + " " + owner.Version;
                            }
                        }
                        DoctorReportPacket packet = r.ToPacket(p.Id);
                        packet.Outcome = outcome ?? "";
                        packet.ServerVersion = DoctorVersion;
                        packet.ServerMods = ev.Mods.UserMods.Select(m => m.Key).ToArray();
                        // In the asker's language: their game may not have the mod whose lang key the question is.
                        packet.ServerTopics = topics.Select(t => t.Id + "|" + WordsIn(lang, t.Question ?? t.Id)).ToArray();
                        packet.ServerTopicMods = topics.Select(t => t.ModId ?? "").ToArray();
                        packet.ServerProfileLeft = Profile.Running ? Math.Max(1, Profile.SecondsLeft) : 0;
                        packet.ServerNetLeft = Net.Running ? Math.Max(1, Net.SecondsLeft) : 0;
                        serverChannel.SendPacket(packet, player);
                    }, Working);
                }

                if (hasFix)
                {
                    WithEvidence(false, ev =>
                    {
                        if (p.FixId == "doctor:profile") profileAsker = player.PlayerUID;
                        if (p.FixId == "doctor:netmeasure") netAsker = player.PlayerUID;
                        if (p.FixId == "doctor:landmeasure") landAsker = player.PlayerUID;
                        // What was read may no longer be true after a fix.
                        RunFixThen(p.FixId, p.FixArg, player, lang, ev, facts, outcome => WithEvidence(true, fresh => Answer(fresh, outcome)), Working);
                    });
                    return;
                }
                WithEvidence(p.Fresh, ev => Answer(ev, null));
            }
            catch (Exception e)
            {
                sapi.Logger.Error("[vintagedoctor] A request from {0} failed: {1}", player.PlayerName, e);
            }
        }

        void OnProfileFinished() => OpenWhenDone(ref profileAsker, Checks.TopicPerf);
        void OnNetFinished() => OpenWhenDone(ref netAsker, Checks.TopicNetwork);
        void OnLandFinished() => OpenWhenDone(ref landAsker, Checks.TopicWorld);

        /// <summary>The same for work whose button remembers who pressed it.</summary>
        public void OpenFor(string uid, string topic, string arg = "") => OpenWhenDone(ref uid, topic, arg);
        /// <summary>On whichever side was asked: this game's own window, or the one of the player who asked the server.</summary>
        public void OpenWhereAsked(string uid, string topic) { if (capi != null) OpenDoctor(topic, ""); else OpenFor(uid, topic); }

        /// <summary>A measured run is done: the page it belongs to opens again on the game of whoever started it.</summary>
        void OpenWhenDone(ref string asker, string topic, string arg = "")
        {
            if (sapi == null) return;
            string uid = asker;
            asker = null;
            if (uid == null) return;
            try
            {
                var player = sapi.World.PlayerByUid(uid) as IServerPlayer;
                bool has;
                lock (gate) has = clientsWithDoctor.Contains(uid);
                if (player != null && has && player.ConnectionState == EnumClientState.Playing) serverChannel.SendPacket(new DoctorOpenPacket { Topic = topic, Arg = arg }, player);
            }
            catch { }
        }

        // ---------------------------------------------------------------- /doctor

        void RegisterCommand(ICoreServerAPI api)
        {
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("doctor")
                .WithDescription("Vintage Doctor: find out what's wrong with the game and its mods. /doctor opens the check-up; /doctor crash, perf, mods, mod [mod id], log, files, world... open one page; /doctor fix [id] [argument] does a fix.")
                .RequiresPrivilege(Privilege.chat)
                .WithArgs(parsers.OptionalWord("page"), parsers.OptionalAll("what"))
                .HandleWith(OnCommand);
        }

        TextCommandResult OnCommand(TextCommandCallingArgs args)
        {
            string topic = (args[0] as string ?? "").Trim();
            string arg = (args[1] as string ?? "").Trim();
            string lang = args.LanguageCode ?? "en";
            // Asked from the console (or by anything that isn't a player): the game writes the answer to its log, see ForConsole.
            bool console = !(args.Caller?.Player is IServerPlayer);
            string Out(string text) => console ? ForConsole(text) : text;
            try
            {
                var player = args.Caller?.Player as IServerPlayer;
                if (player != null)
                {
                    bool has;
                    lock (gate) has = clientsWithDoctor.Contains(player.PlayerUID);
                    if (has && !topic.Equals("fix", StringComparison.OrdinalIgnoreCase))
                    {
                        // The player's game asks back with its own half (its log, its settings), and shows the window.
                        serverChannel.SendPacket(new DoctorOpenPacket { Topic = topic, Arg = arg }, player);
                        return TextCommandResult.Success(Lang.GetL(lang, "vintagedoctor:cmd-opening"));
                    }
                    if (!MaySeeServer(player)) return TextCommandResult.Error(Lang.GetL(lang, "vintagedoctor:cmd-noprivilege", Config.ServerReportPrivilege));
                }
                Evidence ev = EvidenceNow(true);
                // A command has to answer at once. When a mod needs time for its fix or its page, the answer says so,
                // and the result follows in chat (for a player) or in the server's console and log.
                void Later(string text)
                {
                    try
                    {
                        if (player != null) { if (player.ConnectionState == EnumClientState.Playing) player.SendMessage(GlobalConstants.GeneralChatGroup, ChatSafe(text), EnumChatType.CommandSuccess); }
                        else sapi.Logger.Notification("[vintagedoctor] /doctor {0} {1}\n{2}", topic, arg, text);
                    }
                    catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] Could not pass on what a mod delivered later: {0}", e.Message); }
                }
                bool answered = false;
                if (topic.Equals("fix", StringComparison.OrdinalIgnoreCase))
                {
                    string[] parts = arg.Split(new[] { ' ' }, 2);
                    if (parts[0].Length == 0) return TextCommandResult.Error(Out(ChatSafe(Lang.GetL(lang, "vintagedoctor:cmd-fix-usage"))));
                    string now = null;
                    RunFixThen(parts[0], parts.Length > 1 ? parts[1] : "", player, lang, ev, null, outcome =>
                    {
                        ForgetEvidence();
                        if (!answered) now = outcome; else Later(outcome);
                    });
                    answered = true;
                    ForgetEvidence();
                    if (now == null) return TextCommandResult.Success(Lang.GetL(lang, "vintagedoctor:cmd-working"));
                    return now.StartsWith(DoctorReport.WarnMark, StringComparison.Ordinal) ? TextCommandResult.Error(Out(ChatSafe(now))) : TextCommandResult.Success(Out(ChatSafe(now)));
                }
                string page = null;
                BuildPageThen(ev, player, lang, topic, arg, player?.InventoryManager?.ActiveHotbarSlot?.Itemstack, null, false, null, null, false, r =>
                {
                    // The check-up is put in order here, by mod, as the window does for a player.
                    if (r.Key.StartsWith(Pages.Overview + "|", StringComparison.Ordinal)) r = CheckUp(r, ev, player, lang);
                    string text = r.PlainText(sapi.World);
                    string file = SaveText("last-report-server.txt", text);
                    if (file != null) text += "\n" + Lang.GetL(lang, "vintagedoctor:cmd-saved", Anonymise.Short(file));
                    if (!answered) page = text; else Later(text);
                });
                answered = true;
                if (page == null) return TextCommandResult.Success(Lang.GetL(lang, "vintagedoctor:cmd-working"));
                return TextCommandResult.Success(player != null ? ChatSafe(page) : ForConsole(page));
            }
            catch (Exception e)
            {
                sapi.Logger.Error("[vintagedoctor] /doctor failed: {0}", e);
                return TextCommandResult.Error(Out("/doctor failed: " + e.Message + " (the server log has the details)"));
            }
        }

        /// <summary>
        /// Text for chat: the report's marks and anything else the game's font may lack written in ordinary characters
        /// (chat is drawn by the game; the console isn't), then &lt; and &gt; written out, because chat reads them as
        /// markup and a stack trace would break the message.
        /// </summary>
        internal static string ChatSafe(string text) => GameFont.Drawable(text ?? "").Replace("<", "&lt;").Replace(">", "&gt;");

        /// <summary>
        /// Text for the server's console (1.24.1). The game writes a console command's answer to its log as a text with
        /// places for values, so one curly bracket in it (a card about a translation that leaves out a value says which)
        /// made the log give up: "Couldn't write to log file, failed formatting", and the whole page as an error line.
        /// A bracket written twice is written once, which is how the game's own code hands such a text to its log.
        /// Only for what goes back as a command's answer: a text logged with values of its own needs none of this.
        /// </summary>
        internal static string ForConsole(string text) => (text ?? "").Replace("{", "{{").Replace("}", "}}");
    }
}
