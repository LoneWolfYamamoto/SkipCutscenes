// SkipCutscenes: the decisions, without any access to the game (what may be skipped, when, and where the scene goes on).
using System;
using System.Collections.Generic;
using System.Linq;

namespace SkipCutscenes
{
    // Why a cutscene is not skipped on this frame. Ready = everything except the button press is fine.
    internal enum Why
    {
        Ready,
        NotPlaying,        // the cutscene player is not in its playing state
        AlreadySkipped,    // this mod already moved this cutscene to its last second
        NoTimeline,        // the scene object is missing
        SpecialMode,       // gallery replay, or the game is already ending the scene
        GameHandles,       // the game itself lets the player skip this one
        Unresolved,        // the scene, quest, stage or story progress could not be read for sure
        BlockedDemo,       // in BlockedDemoIds
        BlockedQuest,      // in BlockedQuestIds
        StaffRoll,         // the credits of an ending, and the game's way to leave them is not there as expected
        Cart,              // the scene of quest 301, and its cart was not found
        TooShort,          // it is over before it may be skipped
        TooLate,           // about to end by itself
        // the rest only waits: a press is kept until the reason is gone
        TooEarly,          // fewer than the minimum number of frames played
        NotLoaded,         // the game is still preparing the pictures of the scene
        InputClosed,       // the game ignores its skip button now, or a message or Yes/No window is open
        MovieWaits,        // the movie of the staff roll has not played for a second yet
        CartWaits          // the cart of quest 301 does not play the motion of the scene yet
    }

    // One reading of the cutscene player, taken on the game's own thread.
    internal struct DemoView
    {
        internal int State;
        internal bool TimelineAlive;
        internal byte Replay, Stopping, Closing, Closing2, Voted, Fading;   // all 0 while an ordinary cutscene plays
        internal bool GameSkips;           // the game's own answer to "can the player skip this scene?"
        internal string Unresolved;        // what could not be read (null = everything is known)
        internal int DemoId;
        internal int Kind, KindValue;      // what starts the scene in the game's list, and for which quest or story step
        internal int QuestId;
        internal bool QuestActive;
        internal int Stage;
        internal bool InputClosed;
        internal bool Loaded;              // the game's "scene is prepared" flag
        internal float Frame;
        internal int Total;
        internal bool Skipped;
        internal bool RollKnown;           // the game's way to leave a staff roll was found and checked
        internal int MovieSteps;           // for so many frames of this scene the movie of the staff roll has played
        internal bool CartKnown, CartReady;    // the game's code for the cart was found and checked; the cart plays the motion of the scene
    }

    internal static class SkipRules
    {
        internal const int StatePlaying = 5;
        // Frames are frames of the scene, 60 = 1 second.
        internal const int MinFramesLow = 120, MinFramesHigh = 1200, MinFramesDefault = 120;
        internal const int LongFramesDefault = 480;
        internal const int NoFlagFrames = 300;     // the minimum for the cutscenes in NoLoadedFlag
        internal const int LoadedAnyway = 1500;    // a safety limit, later than every minimum: 25 seconds without the "prepared" flag
        internal const int LastFrames = 60;        // the last second is left to the game
        internal const int KindQuest = 1, KindQuestEnd = 4;
        internal const int MaxBlocked = 300;

        // Where a skipped cutscene goes on: at its last second. The game plays that second and ends the scene itself, as if it
        // had been watched. So the hunter, the monsters and the Palico stand where the scene leaves them, the last sounds of the
        // scene (they start the music and bring back the sounds of the map) are played, and the screen is dark or bright as
        // planned. An end in the middle of a scene would leave out all of that, so no scene is ended at once.
        // On the way there, the scene stops for one frame each at a few places in some scenes: see Timeline.Stops.
        internal static float LastSecond(int total) => total - LastFrames;

        // Cutscenes and quests that are never skipped: none, unless the player adds some.
        internal static readonly int[] DefaultBlockedDemos = { };
        internal static readonly int[] DefaultBlockedQuests = { };

        // The staff rolls of the two endings. Their credits are a movie in a window of its own, beside the scene. The game has a
        // complete way to leave them early, but never offers it to the player: a mark on the cutscene player. When it is set, the
        // picture fades out, the scene goes to its end and the ending goes on. This mod sets that mark; it does not move these two
        // scenes itself. The ending looks once whether the movie plays, so nothing is done before the movie has played for a
        // second. The movie is shorter than the scene: what has played once counts until the scene is over.
        internal static readonly int[] StaffRolls = { 500, 1300 };
        internal const int MovieFrames = 60, MovieHasPlayed = 600;    // seen first after so many frames: the movie has played by then
        internal static bool IsStaffRoll(int demoId) => Array.IndexOf(StaffRolls, demoId) >= 0;

        // The start of The Best Kind of Quest (301). The researchers' cart is not part of the scene: beside it, the cart plays a
        // motion of its own that is as long as the scene, and it obeys the quest only after that. If only the scene were moved,
        // the quest would go on without the cart; players of another skip mod got stuck later in this quest. So the cart's motion
        // is moved by the same amount, and both end together as usual. When the cart is not found in this state within ten
        // seconds, the scene is left alone.
        internal const int CartScene = 56, CartGiveUp = 600;

        // While a scene plays, the game prepares its pictures in the background and sets a flag when that is done, also when
        // it found nothing to load. An end before that would leave the flag set during normal play and blur the pictures there,
        // so the flag is waited for. Only for these four cutscenes the game never sets it: they get a longer minimum instead.
        internal static readonly int[] NoLoadedFlag = { 52, 78, 1003, 1006 };

        // The first meeting with Odogaron. Another skip mod, which does not wait for anything, was reported to crash the game here
        // and in the quests against Fatalis; the advice for those was to wait some seconds. The cause was never found, so this
        // scene gets the longer minimum too.
        internal static readonly int[] LongScenes = { 19 };

        // ---------- music ----------
        // The game numbers its sound events. The music of a cutscene is 1000 + the number of the cutscene, and 20000 + it from
        // cutscene 1000 on. It is one long piece that starts with the scene and is not tied to it: after a skip it would play on
        // for as long as the scene would have lasted. So it is stopped, and only it: all other music that a scene has started by
        // then (of the quest, of the hub, of the staff roll) and the sounds of the map belong to what comes next.
        internal static int MusicNumber(int demoId) => demoId + (demoId < 1000 ? 1000 : 20000);

        // Cutscenes whose own music goes on after them in the game too:
        //   1           it is repeated while the character is created, until cutscene 2 starts its own
        //   78          a scene in the hub; its last part is repeated until the game changes the music
        //   1037        it is also the music of the staff roll 1300, which has none of its own; the loading screen after that ends it
        internal static readonly int[] MusicGoesOn = { 1, 78, 1037 };

        // The number of the music to stop after a skip, 0 = none.
        internal static int MusicToStop(int demoId) => Array.IndexOf(MusicGoesOn, demoId) >= 0 ? 0 : MusicNumber(demoId);

        // The sound part of the game's own skip stops the voices and effects of a scene and sets the volumes back. It is made for
        // a scene that is cut off. In these three it would undo what the scene has prepared, so it is left out:
        //   2, 79       it also clears the choice of the music for the quest, which the scene has already made if it is skipped late
        //   78          it also stops the music that goes on after the scene
        internal static readonly int[] NoSkipSound = { 2, 78, 79 };
        internal static bool HasSkipSound(int demoId) => Array.IndexOf(NoSkipSound, demoId) < 0;

        // The Black Dragon and Dawn's Triumph: long scenes with a lot to load, so they get a longer minimum of their own.
        internal static bool IsLongQuest(int questId) => questId is 51612 or 51613;

        internal static int ClampMinFrames(int v) => Math.Min(MinFramesHigh, Math.Max(MinFramesLow, v));

        internal static int MinFramesFor(int questId, int minFrames, int longFrames) =>
            IsLongQuest(questId) ? Math.Max(ClampMinFrames(minFrames), ClampMinFrames(longFrames)) : ClampMinFrames(minFrames);

        // the first frame on which this cutscene may be skipped
        internal static int EarliestFrame(in DemoView v, int minFrames, int longFrames)
        {
            int first = MinFramesFor(v.QuestId, minFrames, longFrames);
            if (Array.IndexOf(NoLoadedFlag, v.DemoId) >= 0) first = Math.Max(first, NoFlagFrames);
            if (Array.IndexOf(LongScenes, v.DemoId) >= 0) first = Math.Max(first, LongFramesDefault);
            return first;
        }

        // null (a json without the list, or with "null") counts as the default list
        internal static bool IsListed(IReadOnlyList<int> ids, int[] defaults, int id)
        {
            if (ids == null) return Array.IndexOf(defaults, id) >= 0;
            for (int i = 0; i < ids.Count; i++) if (ids[i] == id) return true;
            return false;
        }

        internal static List<int> CleanIds(IEnumerable<int> ids, int[] defaults) =>
            ids == null ? new List<int>(defaults) : ids.Where(i => i > 0 && i <= 99999).Distinct().OrderBy(i => i).Take(MaxBlocked).ToList();

        // "81, 82 500" -> numbers; bad = the parts that are not a number from 1 to 99999
        internal static List<int> ParseIds(string text, out List<string> bad)
        {
            bad = new List<string>();
            var ids = new List<int>();
            foreach (var part in (text ?? "").Split(new[] { ',', ' ', ';', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) && id > 0 && id <= 99999) ids.Add(id);
                else bad.Add(part);
            }
            return CleanIds(ids, Array.Empty<int>());
        }

        // Everything that belongs to the cutscene itself (not the button or the moment).
        internal static Why CheckScene(in DemoView v, IReadOnlyList<int> blockedDemos, IReadOnlyList<int> blockedQuests)
        {
            if (v.State != StatePlaying) return Why.NotPlaying;
            if (v.Skipped) return Why.AlreadySkipped;
            if (!v.TimelineAlive) return Why.NoTimeline;
            if (v.Replay != 0 || v.Stopping != 0 || v.Closing != 0 || v.Closing2 != 0 || v.Voted != 0 || v.Fading != 0) return Why.SpecialMode;
            if (v.GameSkips) return Why.GameHandles;
            if (v.Unresolved != null || v.DemoId <= 0 || v.Stage <= 0) return Why.Unresolved;
            if (IsListed(blockedDemos, DefaultBlockedDemos, v.DemoId)) return Why.BlockedDemo;
            if (IsListed(blockedQuests, DefaultBlockedQuests, v.QuestId)) return Why.BlockedQuest;
            if (v.Kind is KindQuest or KindQuestEnd && IsListed(blockedQuests, DefaultBlockedQuests, v.KindValue)) return Why.BlockedQuest;
            if (IsStaffRoll(v.DemoId) && !v.RollKnown) return Why.StaffRoll;
            if (v.DemoId == CartScene && (!v.CartKnown || !v.CartReady && v.Frame > CartGiveUp)) return Why.Cart;
            return Why.Ready;
        }

        // The moment: called only for a cutscene that CheckScene allows.
        internal static Why CheckMoment(in DemoView v, int minFrames, int longFrames)
        {
            if (float.IsNaN(v.Frame) || v.Total <= 0) return Why.TooLate;
            int first = EarliestFrame(v, minFrames, longFrames);
            if (first >= v.Total - LastFrames) return Why.TooShort;
            if (v.Frame >= v.Total - LastFrames) return Why.TooLate;
            if (v.Frame < first) return Why.TooEarly;
            if (!v.Loaded && v.Frame < LoadedAnyway && Array.IndexOf(NoLoadedFlag, v.DemoId) < 0) return Why.NotLoaded;
            if (v.InputClosed) return Why.InputClosed;
            if (IsStaffRoll(v.DemoId) && v.MovieSteps < MovieFrames) return Why.MovieWaits;
            if (v.DemoId == CartScene && !v.CartReady) return Why.CartWaits;
            return Why.Ready;
        }

        // Does a press stay valid while this is the reason?
        internal static bool OnlyWaits(Why w) => w is Why.Ready or Why.TooEarly or Why.NotLoaded or Why.InputClosed or Why.MovieWaits or Why.CartWaits;

        // Reasons that hold for the whole cutscene.
        internal static bool NeverSkipped(Why w) => w is Why.BlockedDemo or Why.BlockedQuest or Why.StaffRoll or Why.Cart or Why.Unresolved;
    }

    // Follows one playing of one cutscene. All members are used on the game's thread only.
    internal sealed class DemoTrack
    {
        internal long Timeline;
        internal int EntryId;              // its number in the game's list of scenes (not the cutscene number)
        internal int DemoId;               // the cutscene number, 0 = not known
        internal string Unresolved;        // why the number is not known
        internal int Number;               // 1, 2, 3 ... in this session
        internal int Steps;                // frames seen
        internal float FirstFrame, LastFrame;
        internal int Total;
        internal bool Skipped;             // moved to its last second by this mod
        internal float MovedTo;            // the frame of the last move, until the next step has confirmed it (0 = no move)
        internal readonly Queue<float> Path = new();   // the moves that are still to come, one per step
        internal bool Pressed;             // a press that has not been carried out yet
        internal int Presses;              // presses seen
        internal Why Reason = Why.NotPlaying;
        internal long HintSince;           // tick of the first frame on which the hint made sense (0 = not yet)
        internal long RefusedAt;           // tick of the last press that did nothing (0 = none)
        private int _leftSeen;
        private bool _started, _idleSeen;

        // true when this frame belongs to a new playing: the first one, after the player left its playing state, another
        // scene object, or a frame counter that went back
        internal bool Begin(long timeline, int entryId, float frame, int leftCount)
        {
            bool same = _started && timeline == Timeline && entryId == EntryId && leftCount == _leftSeen && !(frame < LastFrame - 5f);
            _leftSeen = leftCount;
            if (same) return false;
            _started = true;
            Timeline = timeline; EntryId = entryId;
            DemoId = 0; Unresolved = null; Steps = 0; FirstFrame = frame; LastFrame = frame; Total = 0;
            Skipped = false; MovedTo = 0; Path.Clear(); Pressed = false; Presses = 0; Reason = Why.NotPlaying; HintSince = 0; RefusedAt = 0;
            _idleSeen = false;
            Number++;
            return true;
        }

        internal void Forget() { _started = false; Pressed = false; }

        // down = the game reports a new press of its skip button on this frame. Only a press after a frame without one
        // counts, so a button pressed before the cutscene began does nothing.
        internal bool Feed(bool down)
        {
            if (!down) { _idleSeen = true; return false; }
            if (!_idleSeen) return false;
            Presses++;
            Pressed = true;
            return true;
        }
    }

    internal static class Texts
    {
        internal static bool Ja(string language) => string.Equals((language ?? "").Trim(), "ja", StringComparison.OrdinalIgnoreCase);

        internal static string Reason(Why w, bool ja) => w switch
        {
            Why.Ready => ja ? "飛ばせます" : "can be skipped",
            Why.GameHandles => ja ? "ゲーム自身のスキップが使えます" : "the game's own skip works here",
            Why.BlockedDemo => ja ? "飛ばさない場面の一覧にあります" : "on the list of cutscenes that are never skipped",
            Why.BlockedQuest => ja ? "場面を飛ばさないクエストの一覧にあります" : "on the list of quests whose cutscenes are never skipped",
            Why.StaffRoll => ja ? "ゲームのスタッフロールの処理が、いつもと違います" : "the game's code for the staff roll is not as expected",
            Why.Cart => ja ? "クエストの荷車が見つかりません" : "the cart of this quest was not found",
            Why.MovieWaits => ja ? "スタッフロールの映像がまだ始まっていません" : "the movie of the staff roll has not started yet",
            Why.CartWaits => ja ? "クエストの荷車を待っています" : "waiting for the cart of this quest",
            Why.AlreadySkipped => ja ? "飛ばしました" : "skipped, its last second is playing",
            Why.Unresolved => ja ? "どの場面かを確かめられないので飛ばしません" : "not skipped: the game's data for this scene could not be read",
            Why.SpecialMode => ja ? "ゲームが終わらせている途中か、ギャラリーの再生です" : "gallery replay, or the game is already ending it",
            Why.TooEarly => ja ? "始まったばかりです" : "only just started",
            Why.NotLoaded => ja ? "ゲームがまだ準備しています" : "the game is still loading the scene",
            Why.InputClosed => ja ? "メッセージやメニューが開いています" : "a message or menu is open",
            Why.TooShort => ja ? "短い場面なので、飛ばせるようになる前に終わります" : "too short: it is over before the earliest moment for a skip",
            Why.TooLate => ja ? "もう終わるところです" : "about to end by itself",
            _ => ja ? "飛ばせません" : "cannot be skipped",
        };

        // key / pad: the buttons the game itself uses for skipping, null = not known
        internal static string Hint(bool ja, string key, string pad)
        {
            string buttons = key != null && pad != null ? key + " / " + pad : key ?? pad;
            return (ja ? "最後まで早送り: " : "Fast forward to the end: ") + (buttons ?? (ja ? "ゲームのスキップボタン" : "the game's cutscene skip button"));
        }

        internal static string Refused(Why w, bool ja) => (ja ? "この場面は飛ばせません: " : "This one can't be skipped: ") + Reason(w, ja);

        internal static string Waiting(bool ja) => ja ? "まもなく早送りします..." : "Fast forward in a moment...";

        // The pad button of a mask with exactly one bit. The game uses START / Options / Menu for skipping in every pad layout.
        internal static string PadName(uint mask, bool ja) => mask switch
        {
            0x1 => "SELECT (Share, View)",
            0x8 => ja ? "START（Options、Menu）" : "START (Options, Menu)",
            _ => null,
        };

        // The keyboard key of a Windows key code, as the game stores it. The game's default for skipping is X; its other two
        // keyboard presets use Esc and Tab, and the player can choose another key.
        internal static string KeyName(int code)
        {
            if (code >= 'A' && code <= 'Z' || code >= '0' && code <= '9') return ((char)code).ToString();
            if (code >= 0x60 && code <= 0x69) return "Num " + (char)('0' + code - 0x60);
            if (code >= 0x70 && code <= 0x7B) return "F" + (code - 0x6F).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return code switch
            {
                0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter", 0x10 => "Shift", 0x11 => "Ctrl", 0x12 => "Alt", 0x14 => "Caps Lock", 0x1B => "Esc",
                0x20 => "Space", 0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home", 0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
                0x2D => "Insert", 0x2E => "Delete", 0x6A => "Num *", 0x6B => "Num +", 0x6D => "Num -", 0x6E => "Num .", 0x6F => "Num /", 0xBB => "+", 0xBD => "-",
                _ => null,
            };
        }
    }
}
