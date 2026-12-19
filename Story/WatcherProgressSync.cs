using System.Collections.Generic;
using System.Linq;

namespace RainMeadow
{
    // Watcher progress lives in each player's own save state, and only the host's is saved for the lobby.
    // Every copy sends what changed in its own state to the host, which applies it and passes it to the others.
    public static class WatcherProgressSync
    {
        // MiscWorldSaveData.integersWatcher slots that only grow: stable warps (3), Void Weaver encounters (4),
        // warp points sealed (8), rot spreads (9), cycle of the last Prince encounter (11), highest Prince
        // conversation (12), Prince Void Weaver dialog (13) and growth acknowledgement (14).
        private static readonly int[] growingInts = { 3, 4, 8, 9, 11, 12, 13, 14 };

        private class Progress
        {
            public int[] ints = new int[growingInts.Length];
            public int princeStage;
            public bool visitedShop, sawVoidBath;
            public List<string> rot = new(), rotSpread = new(), sealedByAbility = new(), sealedByVoidWeaver = new();
            public Dictionary<string, string> warps = new();

            public static Progress Of(SaveState save)
            {
                var misc = save.miscWorldSaveData;
                var p = new Progress
                {
                    princeStage = PrinceStage(misc),
                    visitedShop = misc.visitedShopRoom,
                    sawVoidBath = save.deathPersistentSaveData.sawVoidBathSlideshow,
                    rot = new(misc.regionsInfectedBySentientRot),
                    rotSpread = new(misc.regionsInfectedBySentientRotSpread),
                    sealedByAbility = new(misc.roomsSealedByWeaverAbility),
                    sealedByVoidWeaver = new(misc.roomsSealedByVoidWeaver),
                    warps = new(misc.discoveredWarpPoints),
                };
                for (int i = 0; i < growingInts.Length; i++) p.ints[i] = misc.integersWatcher[growingInts[i]];
                return p;
            }
        }

        // Each encounter locks the Outer Rim, then unlocking it advances the count. A delayed lock belongs to its original count.
        private static int PrinceStage(MiscWorldSaveData misc) =>
            2 * misc.numberOfPrinceEncounters + (misc.lockedOuterRimProgressionFlag ? 1 : 0);

        private static SaveState? lastSave;
        private static Progress? baseline, last;
        private static bool requestPending;

        public static void Loaded(SaveState save)
        {
            lastSave = null;
            baseline = last = null;
            if (save.saveStateNumber != Watcher.WatcherEnums.SlugcatStatsName.Watcher || save.miscWorldSaveData?.integersWatcher is null) return;
            lastSave = save;
            baseline = last = Progress.Of(save);
            requestPending = !OnlineManager.lobby.isOwner;
        }

        public static void RainWorldGame_Update(On.RainWorldGame.orig_Update orig, RainWorldGame self)
        {
            orig(self);
            if (OnlineManager.lobby == null || self.session is not StoryGameSession session || session.saveState != lastSave || lastSave is null) return;
            if (requestPending && RainMeadow.isStoryMode(out var story))
            {
                requestPending = false;
                OnlineManager.lobby.owner.InvokeOnceRPC(StoryRPCs.RequestWatcherProgress, story.campaignGeneration, lastSave.cycleNumber);
            }
            if (self.clock % 10 == 0 || self.manager.upcomingProcess != null) Flush(lastSave);
        }

        public static void CatchUp(OnlinePlayer player, int cycle)
        {
            if (lastSave is null || lastSave.cycleNumber != cycle || baseline is null) return;
            SendTo(player, cycle, Changes(baseline, Progress.Of(lastSave)));
        }

        public static void Flush(SaveState save)
        {
            if (save != lastSave || last is null || !RainMeadow.isStoryMode(out _)) return;
            var now = Progress.Of(save);
            var ops = Changes(last, now);
            last = now;
            if (ops.Count == 0) return;
            RainMeadow.Debug($"watcher progress changed: {string.Join(", ", ops)}");
            Send(save.cycleNumber, ops, null);
        }

        private static void SendTo(OnlinePlayer player, int cycle, List<string> ops)
        {
            if (!RainMeadow.isStoryMode(out var story)) return;
            // The serializer writes the list length as one byte.
            for (int i = 0; i < ops.Count; i += byte.MaxValue)
                player.InvokeOnceRPC(StoryRPCs.WatcherProgressChanged, story.campaignGeneration, cycle,
                    ops.GetRange(i, System.Math.Min(byte.MaxValue, ops.Count - i)));
        }

        private static void Send(int cycle, List<string> ops, OnlinePlayer? except)
        {
            if (OnlineManager.lobby.isOwner)
            {
                foreach (var player in OnlineManager.players)
                    if (!player.isMe && player != except) SendTo(player, cycle, ops);
            }
            else SendTo(OnlineManager.lobby.owner, cycle, ops);
        }

        private static List<string> Changes(Progress from, Progress to)
        {
            var ops = new List<string>();
            for (int i = 0; i < growingInts.Length; i++)
            {
                if (to.ints[i] > from.ints[i]) ops.Add($"int\t{growingInts[i]}\t{to.ints[i]}");
            }
            if (to.princeStage > from.princeStage) ops.Add($"prince\tstage\t{to.princeStage}");
            if (to.visitedShop && !from.visitedShop) ops.Add("bool\tvisitedShop\t1");
            if (to.sawVoidBath && !from.sawVoidBath) ops.Add("bool\tsawVoidBath\t1");
            ListChanges(ops, "rot", from.rot, to.rot);
            ListChanges(ops, "rotSpread", from.rotSpread, to.rotSpread);
            ListChanges(ops, "sealedByAbility", from.sealedByAbility, to.sealedByAbility);
            ListChanges(ops, "sealedByVoidWeaver", from.sealedByVoidWeaver, to.sealedByVoidWeaver);
            foreach (var kv in to.warps)
            {
                if (!from.warps.TryGetValue(kv.Key, out var old) || old != kv.Value) ops.Add($"warp+\t{kv.Key}\t{kv.Value}");
            }
            foreach (var key in from.warps.Keys)
            {
                if (!to.warps.ContainsKey(key)) ops.Add($"warp-\t{key}\t");
            }
            return ops;
        }

        private static void ListChanges(List<string> ops, string name, List<string> from, List<string> to)
        {
            foreach (var item in to.Except(from)) ops.Add($"add\t{name}\t{item}");
            foreach (var item in from.Except(to)) ops.Add($"remove\t{name}\t{item}");
        }

        private static List<string>? ListNamed(SaveState save, string name) => name switch
        {
            "rot" => save.miscWorldSaveData.regionsInfectedBySentientRot,
            "rotSpread" => save.miscWorldSaveData.regionsInfectedBySentientRotSpread,
            "sealedByAbility" => save.miscWorldSaveData.roomsSealedByWeaverAbility,
            "sealedByVoidWeaver" => save.miscWorldSaveData.roomsSealedByVoidWeaver,
            _ => null,
        };

        public static void Apply(OnlinePlayer from, int cycle, List<string> ops)
        {
            var save = RWCustom.Custom.rainWorld.progression.currentSaveState;
            if (save is null || save != lastSave || save.cycleNumber != cycle) return;
            Flush(save);
            var misc = save.miscWorldSaveData;
            foreach (var op in ops)
            {
                var parts = op.Split('\t');
                if (parts.Length != 3) continue;
                switch (parts[0])
                {
                    case "int":
                        if (int.TryParse(parts[1], out int slot) && growingInts.Contains(slot) && int.TryParse(parts[2], out int value) && value > misc.integersWatcher[slot])
                            misc.integersWatcher[slot] = value;
                        break;
                    case "prince":
                        if (int.TryParse(parts[2], out int stage) && stage > PrinceStage(misc))
                        {
                            misc.numberOfPrinceEncounters = stage / 2;
                            misc.lockedOuterRimProgressionFlag = stage % 2 == 1;
                        }
                        break;
                    case "bool":
                        if (parts[2] != "1") break;
                        if (parts[1] == "visitedShop") misc.visitedShopRoom = true;
                        else if (parts[1] == "sawVoidBath") save.deathPersistentSaveData.sawVoidBathSlideshow = true;
                        break;
                    case "add":
                        if (ListNamed(save, parts[1]) is List<string> addTo && !addTo.Contains(parts[2])) addTo.Add(parts[2]);
                        break;
                    case "remove":
                        ListNamed(save, parts[1])?.Remove(parts[2]);
                        break;
                    case "warp+":
                        misc.discoveredWarpPoints[parts[1]] = parts[2];
                        break;
                    case "warp-":
                        misc.discoveredWarpPoints.Remove(parts[1]);
                        break;
                }
            }
            // local changes went out above, and what arrived is not sent back
            last = Progress.Of(save);
            if (OnlineManager.lobby.isOwner) Send(cycle, ops, from);
        }
    }
}
