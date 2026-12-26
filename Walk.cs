// SkipCutscenes: guided walks and conversations. Fast forward, switched on and off with a button, and running where the game makes the hunter walk.
//
// Fast forward. The game multiplies the time of every frame with one number (mGlobalSpeed, normally 1) and nothing in the game
// ever changes it. While it is switched on, this mod raises it in guided walks and conversations, so the guide, the hunter and
// the waiting times of the quest script all go faster, in their normal order. The longest step of one frame is lowered at the
// same time, so that a slow frame does not become a huge step. Both numbers are put back as soon as it is over.
// Voices are played by the sound engine in real time, and the script waits for them. So while it is fast, a spoken line
// that was on the screen for its normal time is cut with the function the game uses itself, and the pages of a conversation turn
// without the confirm button. Questions are never answered, and it is not fast while one waits for an answer. In an ordinary quest it is
// never fast while a monster is after the hunter.
//
// Running. In a guided walk the quest script marks the hunter with "must walk", again on every frame. This mod takes that mark
// away right after the script has set it, with the game's own function. The script itself is not changed. While the script moves
// the hunter by itself the mark stays.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using SharpPluginLoader.Core.IO;
using SharpPluginLoader.Core.Memory;

namespace SkipCutscenes
{
    // ---------- decisions (no game access) ----------
    internal enum Guide { None, Walk, Line, Talk }

    internal struct GuideView
    {
        internal bool Walk;                // the script makes the hunter walk
        internal long SinceWalk;           // ms since it last did
        internal bool InQuest;             // or on an expedition
        internal bool GuidedQuest;         // it is one of the two first quests
        internal int Story;                // how far the story is, while no quest runs (0 = not known, or in a quest)
        internal bool Line;                // the guide's lines at the edge of the screen
        internal bool Talk;                // the text window
        internal int TalkMode;             // 0 = pages turned by the player, 1 = goes on by itself, 2 = subtitle of a cutscene
        internal bool TalkFocus;           // the text window takes buttons (nothing is open above it)
        internal bool Question;            // an answer is wanted
        internal bool Busy;                // a cutscene, a message window or the pause
        internal bool Others;              // other hunters are in the quest
        internal bool Fight;               // a monster is after the hunter
    }

    internal static class WalkRules
    {
        internal const float SpeedLow = 2f, SpeedHigh = 5f, SpeedDefault = 3f;
        internal const float LongestStep = 3f;             // of one frame, in 60ths of a second (the game itself allows 4)
        // In a village, lines count as a part of the walk that long after the last forced walking. In a quest a fight may follow at once.
        internal const long LineAfterWalkMs = 30000;
        // Where the hunter is far from the guide the script stops forcing the walk, until they are close again.
        internal const long WalkGapMs = 3000;
        internal const long GapMs = 700, GuidedGapMs = 1500;   // between two lines the speed stays (not in an ordinary quest)
        // the first tour of Astera, by the number of the story: the walk behind the guide, then more lines without forced walking
        internal const int TourBegin = 120100, TourFree = 120600, TourEnd = 121100;
        internal const float LineSeconds = 3f;             // game time a spoken line stays at least
        internal const float PageSeconds = 1f;             // game time a finished page stays

        internal static float ClampSpeed(float s) => float.IsFinite(s) ? Math.Clamp(MathF.Round(s * 2f) / 2f, SpeedLow, SpeedHigh) : SpeedDefault;

        // the game applies its limit before it multiplies with the speed
        internal static float Limit(float speed, float gameLimit) => MathF.Min(gameLimit, LongestStep / speed);

        internal static bool Tour(in GuideView v) => !v.InQuest && v.Story >= TourBegin && v.Story < TourEnd;

        internal static Guide Kind(in GuideView v)
        {
            if (v.Busy || v.Others || v.Fight || v.Question) return Guide.None;
            if (v.Talk && v.TalkMode == 2) return Guide.None;
            if (v.Talk && v.TalkMode == 0) return v.TalkFocus ? Guide.Talk : Guide.None;
            bool tour = Tour(v);
            if (v.Walk || tour && v.Story < TourFree || v.GuidedQuest && v.SinceWalk <= WalkGapMs) return Guide.Walk;
            bool guided = tour || v.GuidedQuest || !v.InQuest && v.SinceWalk <= LineAfterWalkMs;
            return guided && (v.Line || v.Talk) ? Guide.Line : Guide.None;
        }
    }

    // The button switches the fast forward on, and the next press switches it off. While it is switched on, the game is fast whenever
    // WalkRules.Kind allows it and normal in between; it does not have to be switched on again for the next line or conversation.
    // The button is also the dash of the hunter. So a press counts only where there is something to fast forward, a button that was
    // down from before does not count, and outside the text window (where nobody dashes) only a short press counts.
    internal sealed class Switch
    {
        internal const long ShortMs = 500;
        internal bool Wanted { get; private set; }             // switched on
        internal bool On { get; private set; }                 // fast on this frame
        private bool _watching, _down;
        private long _downAt, _until;                          // the press that waits for its end (0 = none); the end of the gap

        // Is the button of interest at all on this frame? If not, Feed is called with down = false.
        internal bool Watches(in GuideView v) => On || _downAt != 0 || WalkRules.Kind(v) != Guide.None;

        internal bool Feed(in GuideView v, bool down, long now)
        {
            var kind = WalkRules.Kind(v);
            bool counts = On || kind != Guide.None;
            if (!Watches(v)) _watching = false;
            else
            {
                if (!_watching) _watching = true;              // down on the first frame: from before
                else if (down && !_down && counts)
                {
                    if (kind == Guide.Talk) Wanted = !Wanted;
                    else _downAt = now;
                }
                else if (!down && _downAt != 0)
                {
                    // switching off also counts when the scene was over before the button was up
                    if ((counts || Wanted) && now - _downAt <= ShortMs) Wanted = !Wanted;
                    _downAt = 0;
                }
                _down = down;
            }
            // In the short gaps between two lines the speed stays. In an ordinary quest it does not: a fight may follow at once.
            if (!Wanted) { On = false; _until = 0; }
            else if (v.Busy || v.Others || v.Fight || v.Question) On = false;
            else if (kind != Guide.None)
            {
                On = true;
                _until = now + (v.GuidedQuest || WalkRules.Tour(v) ? WalkRules.GuidedGapMs : WalkRules.GapMs);
            }
            else if (v.InQuest && !v.GuidedQuest || now >= _until) On = false;
            return On;
        }

        internal void Stop() { Wanted = On = _watching = false; _downAt = _until = 0; }
    }

    // ---------- the game code ----------
    internal static class WalkCode
    {
        internal const long MainRva = 0x51C4148, GuiRva = 0x51C4640, VoicesRva = 0x500E940, HuntersRva = 0x500ECA0;
        // the script part of the hunter: void(script object, float seconds), once per frame while a quest or village script runs.
        // The seconds drive the timers of the script, so they have to reach the game's function.
        internal const long ScriptRva = 0xB5BED0, ScriptTypeRva = 0x30C4320;
        internal const long OwnHunterRva = 0x1B42010, ClearMarkRva = 0x1F5E860, StopVoiceRva = 0x1B1B960;
        private const int ScriptSlot = 7;

        private const string ScriptBytes = "40 53 57 41 54 48 83 EC 40 48 8B F9 48 89 6C 24 60 45 33 E4 48 89 74 24 68 41 8B CC 44 39 A7 10 01 00 00";
        // in it: for every script, "must walk" (+0x19) sets mark 0xF3
        private const string WalkBytes = "48 63 C3 48 8D 0C 40 48 8B 87 08 01 00 00 48 C1 E1 06 44 38 64 01 19 74 30 BA F3 00 00 00 48 8B CE E8 ? ? ? ? 48 8B 05 ? ? ? ? F7 40 7C 00 04 00 00";
        private const string MoveBytes = "40 53 48 83 EC 50 80 B9 9C 01 00 00 00 48 8B D9";     // the script moves the hunter (+0x19C = 0)
        private const string OwnHunterBytes = "45 33 C9 4C 8D 41 50 66 0F 1F 84 00 00 00 00 00 33 D2 49 8B C0 83 38 00 7D 0D FF C2 48 83 C0 04 83 FA 02 72 F0 EB 0D " +
            "49 8B 40 F8 48 39 81 40 AE 00 00 74 13 41 FF C1 49 81 C0 40 07 00 00 41 83 F9 18 72 CC 33 C0 C3";
        private const string ClearMarkBytes = "8B C2 44 8B D2 48 C1 E8 05 41 83 E2 1F 4C 8D 04 85 00 00 00 00 45 8B 8C 08 38 89 00 00 41 8B C1 44 0F B3 D0 41 89 84 08 38 89 00 00 " +
            "41 8B 84 08 68 89 00 00 44 0F B3 D0";
        // the time of a frame: limit (+0x9C), then speed (+0xA4), stored at +0x94 and in seconds at +0xA0
        private const string TimeBytes = "F3 0F 10 83 9C 00 00 00 0F 28 F1 0F 2F C8 76 0B F3 0F 11 83 94 00 00 00 0F 28 F0";
        private const string SpeedBytes = "F3 0F 59 B3 A4 00 00 00 48 8D 4C 24 70 33 D2 F3 0F 11 B3 94 00 00 00 F3 0F 5E F3 F3 0F 11 B3 A0 00 00 00";
        private const string StopVoiceBytes = "48 89 5C 24 08 57 48 83 EC 30 80 79 30 00 48 8B D9 0F 29 74 24 20 0F 28 F2 8B FA 75 09 80 3D ? ? ? ? 00 74 0A 48 83 C1 08 FF 15 ? ? ? ? " +
            "48 69 D7 F0 01 00 00 0F 28 CE 48 8D 4B 38 41 B0 01 48 03 CA E8";
        private const string VoicePlaysBytes = "80 B9 C1 01 00 00 00";
        // a line of the guide: the two timers (+0x2988, +0x2970) and its voice (+0x2960)
        private const string LineBytes = "48 89 5C 24 10 48 89 74 24 18 55 57 41 56 48 8D 6C 24 B9 48 81 EC E0 00 00 00 F3 0F 10 49 68 48 8B F1 48 81 C1 88 29 00 00 E8 ? ? ? ? " +
            "F3 0F 10 4E 68 48 8D 9E 70 29 00 00";
        private const string LineVoiceBytes = "8B 86 60 29 00 00 BA 01 00 00 00 0F 45 CA 44 0F B6 C9 83 F8 FF 0F 84 9B 00 00 00 4C 8B 05 ? ? ? ? 48 69 D0 F0 01 00 00 42 0F B6 84 02 F8 01 00 00 46 38 B4 02 F9 01 00 00";
        private const string TimerBytes = "32 C0 38 41 10 74 21 F3 0F 58 49 08 F3 0F 10 41 0C 0F 2F C8 F3 0F 11 49 08";
        // the marks "a line is shown" and "the text window is shown"
        private const string LineShownBytes = "48 8B 83 90 40 01 00 48 85 C0 74 20 F6 40 0C 0E 74 1A F7 80 98 22 00 00 11 00 00 80 75 0A 48 83 B8 88 35 00 00 00 76 04 B0 01 EB 02 32 C0 88 83 D2 46 01 00";
        private const string TalkShownBytes = "48 8B 83 20 3E 01 00 48 85 C0 74 20 F6 40 0C 0E 74 1A F7 80 98 22 00 00 11 00 00 80 75 0A 48 83 B8 20 33 00 00 00 76 04 B0 01 EB 02 32 C0 88 83 C8 46 01 00";
        // the text window: the time of the page, what a button does to the letters, the time after which the page turns
        private const string PageTimeBytes = "F3 0F 58 83 4C 3B 00 00 F3 0F 11 83 4C 3B 00 00";
        private const string LettersBytes = "48 8B 83 08 29 00 00 41 0F B6 F6 81 88 00 02 00 00 00 08 00 00";
        private const string PageAutoBytes = "F3 0F 10 83 B8 3E 00 00 0F 57 F6 0F 2F C6 76 12 0F 2F 83 4C 3B 00 00 77 06";
        private const string QuestionBytes = "0F B6 88 24 3F 00 00 EB 02 32 C9 88 8B 12 47 01 00";

        private static long Rel(long at) => Mem.Read(at, out int d) ? at + 4 + d : 0;

        private sealed class Check
        {
            internal long Exe;
            internal string Problem;
            internal void Bytes(string name, long rva, string pattern) { if (Problem == null && !GameCode.Matches(Exe + rva, pattern)) Problem = name + ": other bytes"; }
            internal void Same(string name, long found, long rva) { if (Problem == null && found != Exe + rva) Problem = $"{name}: +0x{found - Exe:X}, expected +0x{rva:X}"; }
        }

        // The build was checked before. Each gives null when all is as expected, otherwise the first difference.
        internal static string CheckScript(long exe)
        {
            var c = new Check { Exe = exe };
            c.Bytes("script", ScriptRva, ScriptBytes);
            c.Bytes("walk site", 0xB5C200, WalkBytes);
            c.Same("walk site: quest object", Rel(exe + 0xB5C229), GameCode.QuestRva);
            c.Same("script: hunters", Rel(exe + 0xB5C256), HuntersRva);
            c.Same("script: own hunter call", Rel(exe + 0xB5C25B), OwnHunterRva);
            c.Bytes("script: seconds from the caller", 0x257A38, "F3 0F 10 88 A0 00 00 00 E8");
            c.Bytes("script: seconds taken", 0xB3EB6B, "0F 28 F9");
            c.Bytes("own hunter", OwnHunterRva, OwnHunterBytes);
            if (c.Problem == null && (!Mem.Read(exe + ScriptTypeRva + ScriptSlot * 8, out long f) || f != exe + ScriptRva)) c.Problem = "script: another function in the table";
            return c.Problem;
        }

        internal static string CheckRun(long exe)
        {
            var c = new Check { Exe = exe };
            c.Bytes("clear mark", ClearMarkRva, ClearMarkBytes);
            c.Bytes("script move", 0xB5E3B0, MoveBytes);
            return c.Problem;
        }

        internal static string CheckSpeed(long exe)
        {
            var c = new Check { Exe = exe };
            c.Bytes("time limit", 0x225FFB4, TimeBytes);
            c.Bytes("time speed", 0x225FFFD, SpeedBytes);
            c.Bytes("line shown", 0x1ADA35C, LineShownBytes);
            c.Bytes("text shown", 0x1ADA3C3, TalkShownBytes);
            c.Bytes("question", 0x1ADACE8, QuestionBytes);
            c.Same("area object", Rel(exe + 0xB5BF3B), GameCode.AreaRva);
            c.Bytes("village", 0xB5D280, "80 B9 EA D2 00 00 00 74 13");
            c.Bytes("hunted", 0xB5BAB5, "F6 80 3A 89 00 00 01 74 13");
            return c.Problem;
        }

        internal static string CheckLines(long exe)
        {
            var c = new Check { Exe = exe };
            c.Bytes("line", 0x1D95BC0, LineBytes);
            c.Bytes("line voice", 0x1D95C13, LineVoiceBytes);
            c.Same("line: voices", Rel(exe + 0x1D95C31), VoicesRva);
            c.Same("line: timer call", Rel(exe + 0x1D95BEA), 0x1340B00);
            c.Bytes("timer", 0x1340B00, TimerBytes);
            c.Bytes("stop voice", StopVoiceRva, StopVoiceBytes);
            c.Same("stop voice: inner call", Rel(exe + 0x1B1B9A5), 0x1372700);
            c.Bytes("stop voice: playing", 0x137270A, VoicePlaysBytes);
            return c.Problem;
        }

        internal static string CheckPages(long exe)
        {
            var c = new Check { Exe = exe };
            c.Bytes("page time", 0x1D9149F, PageTimeBytes);
            c.Bytes("letters", 0x1D90AF0, LettersBytes);
            c.Bytes("page turn", 0x1D90B59, PageAutoBytes);
            return c.Problem;
        }
    }

    // ---------- the speed of the game ----------
    internal sealed class GameSpeed
    {
        private const int Step = 0x94, Limit = 0x9C, Seconds = 0xA0, Speed = 0xA4;
        private long _main;
        private float _ourSpeed, _ourLimit, _gameLimit;
        private bool _foreign;                 // somebody else changed the speed: hands off until the fast forward is over

        internal bool Set { get; private set; }
        internal float GameSeconds(long main) => Mem.Read(main + Seconds, out float s) && s > 0 && s < 1 ? s : 0;

        // null = done, otherwise why not
        internal string Raise(long main, float speed)
        {
            if (_foreign) return "the speed belongs to somebody else";
            if (Set && (main != _main || !Mem.Read(main + Speed, out float now) || now != _ourSpeed))
            {
                PutBack();
                _foreign = true;
                return "the speed was changed by somebody else";
            }
            if (!Set)
            {
                if (!Mem.Read(main + Speed, out float s) || s != 1f || !Mem.Read(main + Limit, out float l) || !(l >= 1f && l <= 100f))
                {
                    _foreign = true;
                    return "the speed is not the normal one";
                }
                _main = main;
                _gameLimit = l;
            }
            else if (_ourSpeed == speed) return null;
            float limit = WalkRules.Limit(speed, _gameLimit);
            Set = true;
            _ourLimit = limit;
            _ourSpeed = speed;
            // the limit first: a raised speed is never without it
            if (Mem.WriteFloat(main + Limit, limit) && Mem.WriteFloat(main + Speed, speed)) return null;
            PutBack();
            _foreign = true;
            return "the speed could not be written";
        }

        // called on every frame that is not fast
        internal void Lower()
        {
            PutBack();
            _foreign = false;
        }

        private void PutBack()
        {
            if (!Set) return;
            Set = false;
            if (Mem.Read(_main + Speed, out float s) && s == _ourSpeed) Mem.WriteFloat(_main + Speed, 1f);
            if (Mem.Read(_main + Limit, out float l) && l == _ourLimit) Mem.WriteFloat(_main + Limit, _gameLimit);
        }
    }

    // ---------- both features ----------
    internal sealed unsafe class Walk
    {
        // objects
        private const int ScriptList = 0x108, ScriptCount = 0x110, ScriptMoves = 0x19C, ItemSize = 0xC0, ItemWalk = 0x19, ItemMove = 0x3C, MaxItems = 64;
        private const int Controls = 0x14F8, ControlsMove = 0x4F60, Mark = 0xF3, MarkWord = 0x8984;
        private const int MarkBit = 1 << (Mark & 31);
        private const int GuiLine = 0x14090, GuiTalk = 0x13E20, LineShown = 0x146D2, TalkShown = 0x146C8, MessageOpen = 0x146C0, GuiQuestion = 0x14712;
        private const int WindowState = 0x1D04, WindowFlags = 0x229C, WindowFocus = 0x22C1;
        private const int LineId = 0x294C, LineVoice = 0x2960, LineTime = 0x2978, LineLimit = 0x297C, LineShownFor = 0x2990;
        private const int TalkText = 0x2908, TalkId = 0x28F4, TalkMode = 0x3B48, TalkTime = 0x3B4C, TalkVoice = 0x3EB4, TalkAuto = 0x3EB8, TalkDone = 0x3F1D, TalkQuestion = 0x3F24;
        private const int TextFlags = 0x200, TextState = 0x208, AllLetters = 0x800, Typing = 1;
        private const int VoiceSize = 0x1F0, VoicePlays = 0x1F9, VoiceCount = 2;
        private const int Paused = 0x8C, PauseStep = 0x8D, SceneState = 0x58;
        private const int QuestId = 0x4C, QuestActive = 0x12FF0;
        private const int HunterMarks = 0x8938, HuntedBit = 0x10000, AreaHub = 0xD2EA;
        private const int HunterSlots = 24, HunterSlot = 0x58, HunterSlotSize = 0x740;
        private const float VoiceFadeMs = 200f;
        private const long HintMs = 6000, HintPauseMs = 60000;

        private readonly Action<string> _write, _warn;
        private readonly long _exe;
        internal string RunProblem, SpeedProblem, LineProblem, PageProblem;
        internal bool CanRun => RunProblem == null;
        internal bool CanSpeed => SpeedProblem == null;

        internal delegate void ScriptFn(nint script, float seconds);
        private Hook<ScriptFn> _hook;
        private ScriptFn _detour;                              // kept alive: the game holds a pointer to it
        private volatile ScriptFn _original;
        private delegate* unmanaged<nint, nint> _ownHunter;
        private delegate* unmanaged<nint, uint, void> _clearMark;
        private delegate* unmanaged<nint, uint, float, void> _stopVoice;

        private readonly byte[] _items = new byte[ItemSize * MaxItems];
        private readonly Switch _switch = new();
        private readonly GameSpeed _speed = new();
        private volatile Config _config;
        private long _now;                                     // the time of this frame
        private long _walkTick, _walkFirst, _hintSince, _othersAt;
        private bool _walkLogged, _others, _othersLogged;
        private int _runFrames, _walkFrames;
        private volatile bool _off;

        // the button
        private List<Key> _keys = new();
        private List<Button> _buttons = new();
        private object _keysOf, _buttonsOf;
        private const int MaxFails = 300;
        private int _padFailed, _keysFailed;
        internal string BadNames { get; private set; }

        // shared with the render thread
        private volatile string _hint;
        private long _hintTick;
        internal string HintNow(long now) => now - Volatile.Read(ref _hintTick) <= 500 ? _hint : null;

        internal Walk(long exe, Action<string> write, Action<string> warn) { _exe = exe; _write = write; _warn = warn; }

        // ---------- start and end ----------
        internal void Install()
        {
            string script = WalkCode.CheckScript(_exe);
            RunProblem = script ?? WalkCode.CheckRun(_exe);
            SpeedProblem = script ?? WalkCode.CheckSpeed(_exe);
            LineProblem = SpeedProblem ?? WalkCode.CheckLines(_exe);
            PageProblem = SpeedProblem ?? WalkCode.CheckPages(_exe);
            if (script != null) return;
            _ownHunter = (delegate* unmanaged<nint, nint>)(nint)(_exe + WalkCode.OwnHunterRva);
            _clearMark = (delegate* unmanaged<nint, uint, void>)(nint)(_exe + WalkCode.ClearMarkRva);
            _stopVoice = (delegate* unmanaged<nint, uint, float, void>)(nint)(_exe + WalkCode.StopVoiceRva);
            _detour = OnScript;
            _hook = Hook.Create(_exe + WalkCode.ScriptRva, _detour);
            if (_hook != null)
            {
                _original = _hook.Original;
                if (!_hook.IsEnabled) _hook.Enable();
            }
            if (_hook == null || !_hook.IsEnabled) RunProblem = SpeedProblem = LineProblem = PageProblem = "the hook could not be switched on";
        }

        internal string Report() => $"walks: run {RunProblem ?? "ok"}; speed {SpeedProblem ?? "ok"}; lines {LineProblem ?? "ok"}; pages {PageProblem ?? "ok"}";

        // on the game's thread
        internal void Remove()
        {
            _off = true;
            _hint = null;
            _speed.Lower();
            try { PutPageBack(); } catch { }
            try { _hook?.Disable(); } catch { }
        }

        // ---------- running ----------
        private void OnScript(nint self, float seconds)
        {
            var original = _original ?? WaitForOriginal();
            nint own = 0;
            bool had = false;
            try
            {
                own = OwnHunter();
                // set before the script: it comes from somewhere else (an action, a scene) and stays
                had = own != 0 && (!Mem.Read(own + MarkWord, out int marks) || (marks & MarkBit) != 0);
            }
            catch (Exception e) { own = 0; Once("own", $"error in the script hook: {e.GetType().Name}: {e.Message}"); }
            original?.Invoke(self, seconds);
            try { AfterScript(self, own, had); }
            catch (Exception e) { Once("script", $"error in the script hook: {e.GetType().Name}: {e.Message}"); }
        }

        // Only when it runs on another thread in the moment between the hook being set and Hook.Create returning.
        private ScriptFn WaitForOriginal()
        {
            var until = Environment.TickCount64 + 2000;
            ScriptFn f;
            while ((f = _original) == null && Environment.TickCount64 < until) Thread.Yield();
            return f;
        }

        private nint OwnHunter()
        {
            long hunters = Mem.Ptr(_exe + WalkCode.HuntersRva);
            return hunters != 0 ? _ownHunter((nint)hunters) : 0;
        }

        private void AfterScript(long self, long own, bool had)
        {
            var c = _config;
            if (_off || c == null || !c.Enabled) return;
            if (!Mem.Read(self, out long type) || type != _exe + WalkCode.ScriptTypeRva) return;
            long list = Mem.Ptr(self + ScriptList);
            if (list == 0 || !Mem.Read(self + ScriptCount, out int n) || n <= 0 || n > MaxItems || !Mem.ReadBytes(list, _items, n * ItemSize)) return;
            bool walk = false, moves = false;
            for (int i = 0; i < n; i++)
            {
                walk |= _items[i * ItemSize + ItemWalk] != 0;
                moves |= _items[i * ItemSize + ItemMove] != 0;
            }
            if (!walk) return;
            long now = Volatile.Read(ref _now);
            if (now - Volatile.Read(ref _walkTick) > WalkRules.WalkGapMs) { Volatile.Write(ref _walkFirst, now); _runFrames = _walkFrames = 0; }
            Volatile.Write(ref _walkTick, now);
            _walkFrames++;
            if (!c.RunInWalks || !CanRun || had || moves || own == 0) return;
            // the script moves the hunter by itself, for a time or until he is there
            if (!Mem.Read(self + ScriptMoves, out byte still) || still == 0) return;
            long controls = Mem.Ptr(own + Controls);
            if (controls == 0 || !Mem.Read(controls + ControlsMove, out float move) || move > 0) return;
            _clearMark((nint)own, Mark);
            _runFrames++;
        }

        // ---------- every frame (the game's thread, before anything of the frame runs) ----------
        internal void Update(Config c, long now)
        {
            Volatile.Write(ref _now, now);
            _config = c;
            if (_off) return;
            try { UpdateSpeed(c, now); }
            catch
            {
                _switch.Stop();
                _hint = null;
                _speed.Lower();
                try { PutPageBack(); } catch { }
                throw;
            }
        }

        private void UpdateSpeed(Config c, long now)
        {
            long walkTick = Volatile.Read(ref _walkTick);
            bool walk = walkTick != 0 && now - walkTick <= 100;
            LogWalk(c, walk, now);
            if (!c.Enabled || !c.FastForward || !CanSpeed) { _switch.Stop(); End(now, c.Enabled ? "switched off in the settings" : "mod switched off"); _hint = null; return; }
            long main = Mem.Ptr(_exe + WalkCode.MainRva), gui = Mem.Ptr(_exe + WalkCode.GuiRva);
            if (main == 0 || gui == 0) { _switch.Stop(); End(now, "the game's objects are gone"); _hint = null; return; }

            var v = new GuideView { Walk = walk, SinceWalk = walkTick == 0 ? long.MaxValue : now - walkTick };
            v.Busy = !Mem.Read(main + Paused, out byte paused) || !Mem.Read(main + PauseStep, out byte step) || (paused != 0 && step == 0) || !NoScene() ||
                     !Mem.Read(gui + MessageOpen, out byte message) || message != 0;
            v.Line = Mem.Read(gui + LineShown, out byte line) && line != 0;
            long talk = 0;
            if (Mem.Read(gui + TalkShown, out byte shown) && shown != 0 && (talk = Window(gui + GuiTalk)) != 0)
            {
                v.Talk = Mem.Read(talk + TalkMode, out v.TalkMode);
                v.TalkFocus = Mem.Read(talk + WindowFocus, out short focus) && focus != 0 && Mem.Read(talk + WindowFlags, out uint flags) && (flags >> 10 & 1) == 0;
                v.Question = !Mem.Read(gui + GuiQuestion, out byte q) || q != 0 || !Mem.Read(talk + TalkQuestion, out short held) || held != 0;
            }
            v.GuidedQuest = FirstQuests(out v.InQuest);
            v.Story = v.InQuest ? 0 : Story(now);
            v.Fight = v.InQuest && !v.GuidedQuest && Hunted();
            var kind = WalkRules.Kind(v);
            if (kind != Guide.None && v.InQuest)
            {
                if (now - _othersAt > 500) { _othersAt = now; _others = OthersHere(); }
                if (_others)
                {
                    v.Others = true;
                    kind = Guide.None;
                    if (!_othersLogged) { _othersLogged = true; _write("other hunters are in the quest: no fast forward"); }
                }
                else _othersLogged = false;
            }

            // the button is only looked at when it matters
            bool wanted = _switch.Wanted;
            bool on = _switch.Feed(v, _switch.Watches(v) && Down(c), now);
            if (_switch.Wanted != wanted) _write($"button: fast forward switched {(wanted ? "off" : "on")} ({kind}, input locks {InputLocks()})");
            if (on)
            {
                float speed = WalkRules.ClampSpeed(c.FastForwardSpeed);
                bool was = _speed.Set;
                string problem = _speed.Raise(main, speed);
                if (problem != null) { Once("speed " + problem, "no fast forward: " + problem); on = false; if (was) Ended(now, problem); }
                else
                {
                    if (!was) Begun(now, kind, speed, walk, v);
                    else _gameTime += _speed.GameSeconds(main);
                    if (v.Line) CutLine(gui);
                    if (v.Talk && v.TalkMode == 1 && kind != Guide.None) CutSubtitle(talk);
                    if (kind == Guide.Talk) TurnPage(talk);
                }
            }
            else End(now, _switch.Wanted ? "nothing to fast forward" : "button");
            if (kind != Guide.Talk || !on) PutPageBack();
            if (v.Line) LogLine(gui);
            UpdateHint(c, v, kind, on, now);
        }

        // for the log: is another window taking the buttons? (the bits are also set by scripts, so nothing is decided with them)
        private string InputLocks()
        {
            long pad = Mem.Ptr(_exe + GameCode.PadRva);
            return pad != 0 && Mem.Read(pad + 0xE68, out int a) && Mem.Read(pad + 0xE88, out int b) ? $"0x{a:X}/0x{b:X}" : "-";
        }

        private bool NoScene()
        {
            long player = Mem.Ptr(_exe + GameCode.PlayerObjectRva);
            return player != 0 && Mem.Read(player + SceneState, out int state) && state == 0;
        }

        // Quests 1 (on Zorah Magdaros) and 2 (the way to Astera) are guided from start to end. Expeditions have no quest number of
        // their own, so everything outside the villages and hubs counts as a quest.
        private bool FirstQuests(out bool inQuest)
        {
            long quest = Mem.Ptr(_exe + GameCode.QuestRva), area = Mem.Ptr(_exe + GameCode.AreaRva);
            bool real = quest == 0 || !Mem.Read(quest + QuestActive, out int active) || active != -1;
            inQuest = real || area == 0 || !Mem.Read(area + AreaHub, out byte hub) || hub == 0;
            return quest != 0 && real && Mem.Read(quest + QuestId, out int id) && id is 1 or 2;
        }

        // the mark by which the quest scripts know that a monster is after the hunter; not readable counts as yes
        private bool Hunted()
        {
            long own = OwnHunter();
            return own != 0 && (!Mem.Read(own + HunterMarks, out int marks) || (marks & HuntedBit) != 0);
        }

        // how far the story is, from the save data in use; 0 = not known
        private int _story;
        private long _storyAt;
        private int Story(long now)
        {
            if (now - _storyAt < 300) return _story;
            _storyAt = now;
            long save = Mem.Ptr(_exe + GameCode.SaveRva), data = save == 0 ? 0 : Mem.Ptr(save + Plugin.SaveData);
            return _story = data != 0 && Mem.Read(save + Plugin.SaveSlot, out int slot) && slot is >= 0 and <= 9 &&
                            Mem.Read(data + (long)slot * Plugin.SaveSlotSize + Plugin.StoryProgress, out int story) ? story : 0;
        }

        // Another hunter in the quest? The speed would also move what they see: the monsters, and the end of the quest time.
        // What cannot be read counts as yes.
        private bool OthersHere()
        {
            long hunters = Mem.Ptr(_exe + WalkCode.HuntersRva);
            if (hunters == 0) return true;
            long own = _ownHunter((nint)hunters);
            for (int i = 0; i < HunterSlots; i++)
            {
                if (!Mem.Read(hunters + HunterSlot + (long)i * HunterSlotSize, out long one)) return true;
                if (one == 0 || one == own) continue;
                if (!Mem.Read(one + 0xC, out byte state) || (state & 0xE) != 0) return true;
            }
            return false;
        }

        // a window of the game that is alive, otherwise 0
        private static long Window(long at)
        {
            long w = Mem.Ptr(at);
            return w != 0 && Mem.Read(w + 0xC, out byte state) && (state & 0xE) != 0 ? w : 0;
        }

        // ---------- lines and pages while it is fast ----------
        private int _cut, _pages, _lineLogged = int.MinValue;

        private bool StopVoice(int slot)
        {
            long voices = Mem.Ptr(_exe + WalkCode.VoicesRva);
            if (slot < 0 || slot >= VoiceCount || voices == 0 || !Mem.Read(voices + (long)slot * VoiceSize + VoicePlays, out byte plays) || plays == 0) return false;
            _stopVoice((nint)voices, (uint)slot, VoiceFadeMs);
            _cut++;
            return true;
        }

        // The game ends a line when its time is over and its voice has ended. Here only the voice is ended.
        private void CutLine(long gui)
        {
            if (LineProblem != null) return;
            long w = Window(gui + GuiLine);
            if (w == 0 || !Mem.Read(w + WindowState, out int state) || state != 2) return;
            if (!Mem.Read(w + LineShownFor, out float shown) || !(shown >= WalkRules.LineSeconds)) return;
            if (!Mem.Read(w + LineTime, out float time) || !Mem.Read(w + LineLimit, out float limit) || !(time >= limit)) return;
            if (Mem.Read(w + LineVoice, out int slot)) StopVoice(slot);
        }

        private void CutSubtitle(long w)
        {
            if (LineProblem != null || !Mem.Read(w + WindowState, out int state) || state != 2) return;
            if (Mem.Read(w + TalkTime, out float shown) && shown >= WalkRules.LineSeconds && Mem.Read(w + TalkVoice, out int slot)) StopVoice(slot);
        }

        // The text window has a time of its own after which a page turns without a button. It is normally off.
        private long _page;
        private int _pageId;
        private float _pageAuto;

        private void TurnPage(long w)
        {
            if (PageProblem != null || !Mem.Read(w + WindowState, out int state) || state != 2 || !Mem.Read(w + TalkId, out int id)) return;
            if (!Mem.Read(w + TalkDone, out byte done) || done != 0) return;
            if (_page != w || _pageId != id)
            {
                if (!Mem.Read(w + TalkAuto, out float auto)) return;
                _page = w; _pageId = id; _pageAuto = auto;
                _pages++;
            }
            if (!(_pageAuto > 0 && _pageAuto <= WalkRules.PageSeconds)) Mem.WriteFloat(w + TalkAuto, WalkRules.PageSeconds);
            long text = Mem.Ptr(w + TalkText);
            if (text != 0 && Mem.Read(text + TextState, out int typing) && typing == Typing && Mem.Read(text + TextFlags, out int flags) && (flags & AllLetters) == 0)
                Mem.WriteInt(text + TextFlags, flags | AllLetters);
        }

        // The game writes that time anew with every message, so only the message on the screen has to be put back.
        private void PutPageBack()
        {
            long w = _page;
            if (w == 0) return;
            _page = 0;
            if (w == Window(Mem.Ptr(_exe + WalkCode.GuiRva) + GuiTalk) && Mem.Read(w + TalkId, out int id) && id == _pageId && Mem.Read(w + TalkAuto, out float auto) && auto == WalkRules.PageSeconds)
                Mem.WriteFloat(w + TalkAuto, _pageAuto);
        }

        // ---------- the button ----------
        private bool Down(Config c)
        {
            ReadNames(c);
            if (_keysFailed < MaxFails)
                try { foreach (var k in _keys) if (Input.IsDown(k)) return true; }
                catch (Exception e) { _keysFailed++; Once("keys", $"the keyboard could not be read: {e.Message}"); }
            if (_padFailed < MaxFails)
                try { foreach (var b in _buttons) if (Input.IsDown(b)) return true; }
                catch (Exception e) { _padFailed++; Once("pad", $"the controller could not be read: {e.Message}"); }
            return false;
        }

        private void ReadNames(Config c)
        {
            if (ReferenceEquals(_keysOf, c.FastForwardKeys) && ReferenceEquals(_buttonsOf, c.FastForwardButtons)) return;
            _keysOf = c.FastForwardKeys; _buttonsOf = c.FastForwardButtons;
            var bad = new List<string>();
            _keys = Names<Key>(c.FastForwardKeys, bad);
            _buttons = Names<Button>(c.FastForwardButtons, bad);
            BadNames = bad.Count == 0 ? null : string.Join(", ", bad.Take(5));
        }

        internal static List<T> Names<T>(IEnumerable<string> names, List<string> bad) where T : struct, Enum
        {
            var list = new List<T>();
            foreach (var s in names ?? Enumerable.Empty<string>())
            {
                var t = (s ?? "").Trim();
                if (t.Length == 0) continue;
                // a number would be taken for a value of the enum
                if (char.IsLetter(t[0]) && !t.Contains(',') && Enum.TryParse<T>(t, true, out var one) && Enum.IsDefined(one)) { if (!list.Contains(one)) list.Add(one); }
                else bad.Add(t);
            }
            return list;
        }

        internal static string ButtonText(Config c)
        {
            static string Nice(string s) => (s ?? "").Trim() switch
            {
                var k when k.Equals("LeftShift", StringComparison.OrdinalIgnoreCase) => "Shift",
                var k when k.Equals("LeftControl", StringComparison.OrdinalIgnoreCase) => "Ctrl",
                var k when k.Equals("LeftAlt", StringComparison.OrdinalIgnoreCase) => "Alt",
                var k => k,
            };
            var all = (c.FastForwardKeys ?? new List<string>()).Concat(c.FastForwardButtons ?? new List<string>()).Select(Nice).Where(s => s.Length > 0).Distinct();
            var text = string.Join(" / ", all);
            return text.Length > 0 ? text : "-";
        }

        // ---------- the small line on the screen ----------
        private void UpdateHint(Config c, in GuideView v, Guide kind, bool on, long now)
        {
            string hint = null;
            if (c.ShowHint && on) hint = ">> x" + WalkRules.ClampSpeed(c.FastForwardSpeed).ToString("0.#", CultureInfo.InvariantCulture) + "   Stop: " + ButtonText(c);
            else if (c.ShowHint && kind == Guide.Walk)
            {
                if (now - _hintSince > HintPauseMs) _hintSince = now;
                if (now - _hintSince < HintMs) hint = "Fast forward (tap): " + ButtonText(c);
            }
            Volatile.Write(ref _hintTick, now);
            _hint = hint;
        }

        // ---------- log ----------
        private long _begunAt;
        private double _gameTime;
        private int _times;
        private double _allGame, _allReal;

        private void Begun(long now, Guide kind, float speed, bool walk, in GuideView v)
        {
            _begunAt = now; _gameTime = 0; _cut = 0; _pages = 0; _times++;
            _write($"fast forward on ({kind}): x{speed.ToString("0.#", CultureInfo.InvariantCulture)}, walk {walk}, line {v.Line}, text window {(v.Talk ? v.TalkMode.ToString(CultureInfo.InvariantCulture) : "-")}");
        }

        private void End(long now, string why)
        {
            bool was = _speed.Set;
            _speed.Lower();
            PutPageBack();
            if (was) Ended(now, why);
        }

        private void Ended(long now, string why)
        {
            double real = (now - _begunAt) / 1000.0;
            _allReal += real; _allGame += _gameTime;
            _write(FormattableString.Invariant($"fast forward off ({why}): {real:0.0} s, {_gameTime:0.0} s of the game; voices cut {_cut}, messages turned {_pages}"));
        }

        private void LogWalk(Config c, bool walk, long now)
        {
            if (walk == _walkLogged) return;
            _walkLogged = walk;
            if (walk) _write($"guided walk began; run in it: {(c.RunInWalks && CanRun ? "yes" : "no")}");
            else _write($"guided walk over after {(Volatile.Read(ref _walkTick) - Volatile.Read(ref _walkFirst)) / 1000.0:0.0} s: {_walkFrames} frames, free to run in {_runFrames}");
        }

        private void LogLine(long gui)
        {
            long w = Window(gui + GuiLine);
            if (w == 0 || !Mem.Read(w + WindowState, out int state) || state != 2 || !Mem.Read(w + LineId, out int id) || id == _lineLogged) return;
            _lineLogged = id;
            Mem.Read(w + LineLimit, out float limit); Mem.Read(w + LineVoice, out int slot);
            _write(FormattableString.Invariant($"line {id}: shown at least {limit:0.0} s, voice slot {slot}"));
        }

        internal string Counters() => FormattableString.Invariant($"fast forward {_times} times, {_allReal:0.0} s for {_allGame:0.0} s of the game");

        private readonly HashSet<string> _once = new();
        private void Once(string key, string text) { lock (_once) if (!_once.Add(key)) return; _warn(text); }
    }
}
