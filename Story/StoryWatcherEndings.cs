using MonoMod.RuntimeDetour;
using System;

namespace RainMeadow
{
    public partial class RainMeadow
    {
        // Bits of StoryLobbyData.watcherEndings. Known marks that the host has sent its flags.
        public const byte WatcherEndingSpinningTop = 1, WatcherEndingSentientRot = 2, WatcherEndingVoidWeaver = 4;
        public const byte WatcherEndingAscension = 8, WatcherFinalWarpActive = 16, WatcherEndingsKnown = 0x80;

        private static Lobby? watcherEndingsEarnedLobby;
        private static uint watcherEndingsEarnedGeneration;
        private static byte watcherEndingsEarned;

        private void StoryWatcherEndingHooks()
        {
            var t = typeof(PlayerProgression.MiscProgressionData);
            HookWatcherEnding(t, nameof(PlayerProgression.MiscProgressionData.beaten_Watcher_SpinningTop), WatcherEndingSpinningTop);
            HookWatcherEnding(t, nameof(PlayerProgression.MiscProgressionData.beaten_Watcher_SentientRot), WatcherEndingSentientRot);
            HookWatcherEnding(t, nameof(PlayerProgression.MiscProgressionData.beaten_Watcher_VoidWeaver), WatcherEndingVoidWeaver);
            HookWatcherEnding(t, nameof(PlayerProgression.MiscProgressionData.beaten_Watcher_Ascension), WatcherEndingAscension);
        }

        private static void HookWatcherEnding(Type t, string name, byte bit)
        {
            var prop = t.GetProperty(name);
            new Hook(prop.GetGetMethod(), (Func<PlayerProgression.MiscProgressionData, bool> orig, PlayerProgression.MiscProgressionData self) =>
            {
                if (HostWatcherEndings(out byte host))
                    return (host & bit) != 0 || (EarnedWatcherEndings() & bit) != 0;
                return orig(self);
            });
            new Hook(prop.GetSetMethod(), (Action<PlayerProgression.MiscProgressionData, bool> orig, PlayerProgression.MiscProgressionData self, bool value) =>
            {
                orig(self, value);
                if (OnlineManager.lobby is null) return;
                EarnedWatcherEndings();
                watcherEndingsEarned = value ? (byte)(watcherEndingsEarned | bit) : (byte)(watcherEndingsEarned & ~bit);
            });
        }

        // An ending the guest earns in this lobby's current campaign counts even before the host's flags catch up.
        private static byte EarnedWatcherEndings()
        {
            uint generation = isStoryMode(out var story) ? story.campaignGeneration : 0;
            if (watcherEndingsEarnedLobby != OnlineManager.lobby || watcherEndingsEarnedGeneration != generation)
            {
                watcherEndingsEarnedLobby = OnlineManager.lobby;
                watcherEndingsEarnedGeneration = generation;
                watcherEndingsEarned = 0;
            }
            return watcherEndingsEarned;
        }

        // The Watcher ending flags live in each player's own progression file, but they gate the shared campaign
        // (the final warp, the WRSA route, warp sealing, rot). A guest in the host's Watcher game reads the host's flags.
        // The stored values are untouched, so the guest's own file keeps its own flags.
        public static byte StoryWatcherEndings(PlayerProgression.MiscProgressionData data)
        {
            return (byte)(WatcherEndingsKnown
                | (data.integersWatcher[2] == 1 ? WatcherEndingSpinningTop : 0)
                | (data.integersWatcher[3] == 1 ? WatcherEndingSentientRot : 0)
                | (data.integersWatcher[4] == 1 ? WatcherEndingVoidWeaver : 0)
                | (data.integersWatcher[9] == 1 ? WatcherEndingAscension : 0));
        }

        private static bool HostWatcherEndings(out byte endings)
        {
            endings = 0;
            if (!isStoryMode(out var story) || OnlineManager.lobby.isOwner) return false;
            if (story.currentCampaign != Watcher.WatcherEnums.SlugcatStatsName.Watcher) return false;
            if ((story.hostWatcherEndings & WatcherEndingsKnown) == 0) return false;
            // Only inside the game: menus and arena unlocks keep reading the guest's own progression.
            if (RWCustom.Custom.rainWorld?.processManager?.currentMainLoop is not RainWorldGame { session: StoryGameSession }) return false;
            endings = story.hostWatcherEndings;
            return true;
        }
    }
}
