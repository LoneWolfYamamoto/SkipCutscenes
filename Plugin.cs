// SkipCutscenes 1.0.0 "Skip Unskippable Cutscenes" (SharpPluginLoader 2.0, MHW:IB 15.23 = revision 421810)
//
// While a story or quest cutscene plays, a press of the game's own cutscene skip button moves it forward to its last second,
// also in the many cutscenes where the game ignores that button (keyboard X by default, START / Options / Menu on a controller).
//
// How: the game runs one "step" function per frame while a cutscene plays. This mod hooks it and lets the game do its step
// first (always exactly once). Then it asks the game whether the player can skip this scene anyway; if so, it does nothing at
// all. Otherwise, when the button was pressed and everything in Rules.cs allows it, it does the following once, in the same step:
//   1. the scene's play position is set to one second before the end, as the game does when it skips a small scene of its own
//      (in a few scenes it takes some steps to get there),
//   2. the sound part of the game's own skip (not in three scenes, see SkipRules.NoSkipSound),
//   3. the voices, the effects and the music of the scene that still play are faded out.
// The game plays the last second, ends the scene and cleans up, all by itself, as if the scene had been watched to its end: the
// hunter and the monsters stand where the scene leaves them, the music that belongs after it starts, and the story goes on.
// Why no scene is ended in the middle: see SkipRules.LastSecond.
//
// Two things are done differently (see Rules.cs): the staff rolls of the endings are left in the way the game has for it, and
// at the start of quest 301 the cart that belongs to the quest is moved forward together with the scene.
//
// A press that comes too early is kept until the scene is loaded. Apart from the hook no game code is patched, and this mod
// writes only that one number, and in a staff roll the two marks that the game clears itself after it (the motions of the cart
// are started with the game's own function). So there is nothing to put back: switched off or unloaded, the hook only passes through or is gone.
//
// It works the same alone and with other hunters. Every game plays its own cutscene: skipping yours does not skip theirs.
//
// Left to the game: cutscenes it lets the player skip anyway (also those that need every hunter's vote), gallery replays, the
// numbers in BlockedDemoIds, the quests in BlockedQuestIds and scenes that cannot be identified.
//
// Guided walks and conversations are not cutscenes: Walk.cs lets them go faster (a button switches it on and off), and lets the hunter run.
//
// Not together with another mod that changes how cutscenes are skipped: both would act on the same button press. If the
// game's own skip code is changed, this mod switches itself off and says so.
//
// Files: Rules.cs (decisions), Scene.cs (the game's list of scenes, the timeline and the sounds of a scene), Game.cs (memory
// access, the game code used, log file), Walk.cs (guided walks and conversations), this file.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using ImGuiNET;
using Ui = EmbeddedModMenu.Ui;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Actions;
using SharpPluginLoader.Core.Configuration;
using SharpPluginLoader.Core.Entities;
using SharpPluginLoader.Core.Memory;

namespace SkipCutscenes
{
    public class Config : IConfig
    {
        public string Name { get; set; } = "SkipCutscenes";
        // SharpPluginLoader's config-format field. This is not the mod version.
        public string Version { get; set; } = "1";
        public bool Enabled { get; set; } = true;
        // true = this mod skips cutscenes by itself as soon as it may, without a button press. Cutscenes that the game lets the
        // player skip are not included: they still need the button.
        public bool AutoSkip { get; set; } = false;
        // a cutscene must have played this many frames (60 = 1 second) before it is skipped; kept between 120 and 1200
        public int MinFrames { get; set; } = SkipRules.MinFramesDefault;
        // the same for the quests The Black Dragon (51612) and Dawn's Triumph (51613); the larger of the two numbers counts there
        public int FatalisMinFrames { get; set; } = SkipRules.LongFramesDefault;
        // cutscene numbers that are never skipped (see Rules.cs)
        public List<int> BlockedDemoIds { get; set; } = new(SkipRules.DefaultBlockedDemos);
        // quest numbers whose cutscenes are never skipped (see Rules.cs)
        public List<int> BlockedQuestIds { get; set; } = new(SkipRules.DefaultBlockedQuests);
        // guided walks and conversations: one of the buttons switches the fast forward on and off (names as in SharpPluginLoader)
        public bool FastForward { get; set; } = true;
        public float FastForwardSpeed { get; set; } = WalkRules.SpeedDefault;   // 2 to 5
        public List<string> FastForwardKeys { get; set; } = new() { "LeftShift" };
        public List<string> FastForwardButtons { get; set; } = new() { "R1" };
        // the hunter can run where the game makes the hunter walk
        public bool RunInWalks { get; set; } = true;
        // a small line on the screen for the first seconds in which a cutscene can be skipped
        public bool ShowHint { get; set; } = true;
        // "en" or "ja": the settings screen. The hints over the game are always in English.
        public string Language { get; set; } = "en";
        // own log file in <plugin folder>\SkipCutscenes\logs
        public bool WriteLog { get; set; } = false;
    }

    public unsafe class Plugin : IPlugin
    {
        public string Name => "SkipCutscenes";
        public string Author => "LoneWolfYamamoto";
        private const string Ver = "1.0.0";

        private const int SkipCommand = 0x15;                  // the game's number of its cutscene skip command
        private const int HintMs = 6000, RefusedMs = 3000, StuckMs = 10000, AfterMs = 30000;
        private const float SoundFadeMs = 200f;

        // the cutscene player
        private const int OTimeline = 0x38, OState = 0x58, OEntryId = 0x5C, OTotal = 0x6C, OVoted = 0x90, OList = 0xA0;
        private const int OClosing = 0x4D0, OStopping = 0x4D1, OReplay = 0x4D3, OClosing2 = 0x4F0, OFading = 0x6A8, ObjectSize = 0x6B0;
        // other objects
        private const int QuestId = 0x4C, QuestActive = 0x12FF0, AreaStage = 0xD328, AreaHub = 0xD2EA;
        private const int SkipInputClosed = 0x146CA, MessageOpen = 0x146C0;   // bytes: the game ignores its skip button; a message or Yes/No window is queued or open
        internal const int SaveSlot = 0xA0, SaveData = 0xA8, SaveSlotSize = 0x26CC00, StoryProgress = 0x102424, SeenList = 0x104D08, SeenCount = 200;
        private const int SceneLoaded = 0x219C5D;
        private const int PadMasks = 0x1000, KeyCodes = 0xA50, KeyCodeSize = 0x18, KeyCodeCount = 0x10;
        private const int SoundNames = 0x540, MusicNames = 0x68;

        public delegate void StepFn(nint player);

        private Config _config;
        private bool _saveBroken;
        private string _languageSeen;
        private long _saveAt;                                  // tick at which changed settings are saved (0 = nothing to save)
        private volatile bool _unloading;
        private volatile bool _ready;                          // game code found and checked, hook on
        private volatile string _offReason = "not loaded";
        private readonly LogFile _log = new();
        private readonly GameCode _code = new();
        private long _exe, _exeEnd;
        private string _pluginDir = "";

        private Hook<StepFn> _stepHook;
        private StepFn _stepDetour;                            // kept alive: the game holds a pointer to it
        private volatile StepFn _stepOriginal;
        // The game may still hold pointers into this plugin after an unload, so the instance is never collected.
        private static GCHandle _keepAlive;

        // the game functions (set only after every check passed)
        private delegate* unmanaged<nint, byte> _gameSkips;                   // can the player skip this scene anyway?
        private delegate* unmanaged<nint, int> _sceneNumber;                  // the cutscene number, -1 = none
        private delegate* unmanaged<nint, int, void> _skipSound;              // (sound object, cutscene number)
        private delegate* unmanaged<nint, nint, uint, float, void> _stopEvent; // (sound object, owner, sound, fade in ms)
        private delegate* unmanaged<uint, byte> _commandPressed;
        private delegate* unmanaged<nint, byte*, int, byte> _hasEvent;        // (names, name, -1)
        private delegate* unmanaged<nint, void> _leaveRoll;                   // the game's own request to leave a staff roll; null = not known
        private delegate* unmanaged<byte> _promptButton;                      // was a button pressed that opens the game's skip prompt?
        private delegate* unmanaged<nint, uint, float, float, float, ulong, void> _startMotion; // null = the cart is not known

        // used on the game's thread only
        private readonly DemoTrack _demo = new();
        private readonly byte[] _object = new byte[ObjectSize];
        private readonly byte[] _entryBuffer = new byte[SceneEntry.Size];
        private SceneEntry _scene;                             // the list entry of the scene that plays
        private readonly List<uint> _sounds = new();
        private string _hintText;
        private int _movieSteps;                               // see DemoView.MovieSteps
        private long _cart;
        private long _rollTimeline;                            // the staff roll that is being left (0 = none)

        // shared with OnUpdate and the render thread
        private int _leftCount;                                // grows on every frame on which no cutscene is playing
        private volatile string _hint;                         // the hint to draw (null = none)
        private long _hintTick;                                // when it was last confirmed
        private long _skipTick;                                // when this mod skipped a cutscene that has not closed yet (0 = none)
        private int _skipDemo;
        private long _afterUntil;                              // the log follows what happens after a skip until this tick
        private int _afterActions;

        // the last cutscene, for the settings screen
        private sealed class LastScene { internal int Id; internal Why Why; internal bool Skipped; }
        private volatile LastScene _last;

        // counters for the log
        private Walk _walk;                                    // guided walks and conversations
        private int _demos, _skips, _autoSkips, _presses, _refusals, _closed, _stuck, _playedOut, _gameEnded, _soundsStopped;

        public PluginData Initialize() => new PluginData();

        // ---------- start ----------
        public void OnLoad()
        {
            EmbeddedModMenu.EmbeddedMenu.Attach(this);
            try
            {
                if (!_keepAlive.IsAllocated) _keepAlive = GCHandle.Alloc(this, GCHandleType.Normal);
                LoadConfig();
                FindFolders();
                if (_config.WriteLog) OpenLog();
                Install();
                InstallWalk();
                Header();
                if (_ready) Log.Info($"[SkipCutscenes] loaded {Ver}: ready, enabled={_config.Enabled}, auto skip={_config.AutoSkip}");
                else Log.Warn($"[SkipCutscenes] loaded {Ver}: OFF, nothing is changed: {_offReason}");
            }
            catch (Exception e)
            {
                _config ??= new Config();
                _ready = false;
                _offReason = $"{e.GetType().Name}: {e.Message}";
                try { _stepHook?.Disable(); } catch { }
                try { _walk?.Remove(); } catch { }
                _walk = null;
                try { Log.Error($"[SkipCutscenes] load failed, the mod does nothing: {_offReason}"); } catch { }
            }
        }

        private void LoadConfig()
        {
            try { _config = ConfigManager.GetConfig<Config>(this) ?? new Config(); }
            catch (Exception e)
            {
                _config = new Config();
                _saveBroken = true;
                Log.Warn($"[SkipCutscenes] could not read SkipCutscenes.json, using the defaults and NOT overwriting the file: {e.Message}");
            }
            _config.MinFrames = SkipRules.ClampMinFrames(_config.MinFrames);
            _config.FatalisMinFrames = SkipRules.ClampMinFrames(_config.FatalisMinFrames);
            _config.BlockedDemoIds = SkipRules.CleanIds(_config.BlockedDemoIds, SkipRules.DefaultBlockedDemos);
            _config.BlockedQuestIds = SkipRules.CleanIds(_config.BlockedQuestIds, SkipRules.DefaultBlockedQuests);
            _config.FastForwardSpeed = WalkRules.ClampSpeed(_config.FastForwardSpeed);
            _config.FastForwardKeys ??= new List<string>();
            _config.FastForwardButtons ??= new List<string>();
            _config.Language = Texts.Ja(_config.Language) ? "ja" : "en";
            if (!_saveBroken)
            {
                // writes the file with every setting (a file without some of them gets them with their defaults)
                try { ConfigManager.SaveConfig<Config>(this); }
                catch (Exception e)
                {
                    _saveBroken = true;
                    Log.Warn($"[SkipCutscenes] could not write SkipCutscenes.json (read-only or locked?), the values read are used: {e.Message}");
                }
            }
            _configGuard = new ConfigGuard(BeforeConfigUnload);
        }

        private void FindFolders()
        {
            var m = Process.GetCurrentProcess().MainModule;
            _exe = m != null ? m.BaseAddress.ToInt64() : 0;
            _exeEnd = _exe + (m?.ModuleMemorySize ?? 0);
            string game = m?.FileName != null ? Path.GetDirectoryName(m.FileName) : Environment.CurrentDirectory;
            _pluginDir = Path.Combine(game ?? "", "nativePC", "plugins", "CSharp", "SkipCutscenes");
        }

        private void Install()
        {
            var problem = _code.Locate(_exe, p => (PatternScanner.Scan(p) ?? new List<nint>()).Select(a => (long)a).ToList());
            if (problem != null) { _offReason = problem; return; }
            Bind();
            _stepDetour = OnStep;
            _stepHook = Hook.Create(_code.Step, _stepDetour);
            if (_stepHook == null) { _offReason = "the hook could not be created"; return; }
            _stepOriginal = _stepHook.Original;
            if (!_stepHook.IsEnabled) _stepHook.Enable();
            if (!_stepHook.IsEnabled) { _offReason = "the hook could not be switched on"; return; }
            _offReason = null;
            _ready = true;
        }

        // Works also when the part for the cutscenes is off (for example because of another mod that skips them).
        private void InstallWalk()
        {
            if (!GameCode.RightBuild(_exe)) return;
            var walk = new Walk(_exe, Write, Warn);
            _walk = walk;                                      // first: the hook has to stay reachable whatever happens in Install
            walk.Install();
            _code.Report.Append("; " + walk.Report());
            if (!walk.CanRun || !walk.CanSpeed) Warn(walk.Report());
        }

        private void Bind()
        {
            _gameSkips = (delegate* unmanaged<nint, byte>)(nint)_code.Gate;
            _sceneNumber = (delegate* unmanaged<nint, int>)(nint)_code.Number;
            _skipSound = (delegate* unmanaged<nint, int, void>)(nint)_code.SkipSound;
            _stopEvent = (delegate* unmanaged<nint, nint, uint, float, void>)(nint)_code.StopEvent;
            _commandPressed = (delegate* unmanaged<uint, byte>)(nint)_code.Pressed;
            _hasEvent = (delegate* unmanaged<nint, byte*, int, byte>)(nint)_code.HasEvent;
            string rolls = GameCode.CheckRolls(_exe), cart = GameCode.CheckCart(_exe);
            if (rolls == null)
            {
                _leaveRoll = (delegate* unmanaged<nint, void>)(nint)(_exe + GameCode.RollSkipRva);
                _promptButton = (delegate* unmanaged<byte>)(nint)(_exe + GameCode.PromptButtonRva);
            }
            if (cart == null) _startMotion = (delegate* unmanaged<nint, uint, float, float, float, ulong, void>)(nint)(_exe + GameCode.MotionStartRva);
            _code.Report.Append($"; staff rolls {rolls ?? "ok"}; cart {cart ?? "ok"}");
        }

        // ---------- the hook ----------
        private void OnStep(nint player)
        {
            var original = _stepOriginal ?? WaitForOriginal();
            bool held = _rollTimeline != 0 && HoldRoll(player);
            original?.Invoke(player);
            if (held) ReleaseRoll(player);
            try { AfterStep(player); }
            catch (Exception e) { _hint = null; Error("cutscene step", e); }
        }

        // Only when a step runs on another thread in the moment between the hook being set and Hook.Create returning.
        private StepFn WaitForOriginal()
        {
            var until = Environment.TickCount64 + 2000;
            StepFn f;
            while ((f = _stepOriginal) == null && Environment.TickCount64 < until) Thread.Yield();
            return f;
        }

        // While a staff roll is being left: true = one of the buttons that open the game's skip prompt was pressed on this frame, so the
        // step runs once without looking at the marks.
        private bool HoldRoll(long player)
        {
            if (!Mem.Read(player + OState, out int state) || state != SkipRules.StatePlaying || Mem.Ptr(player + OTimeline) != _rollTimeline ||
                !Mem.Read(player + StaffRoll.Leave, out byte leave) || leave == 0) { _rollTimeline = 0; return false; }
            return _promptButton() != 0 && Mem.WriteByte(player + StaffRoll.Allowed, 0);
        }

        // The game clears both marks when the scene is over. Until then the second one is set again.
        private static void ReleaseRoll(long player)
        {
            if (Mem.Read(player + StaffRoll.Leave, out byte leave) && leave != 0) Mem.WriteByte(player + StaffRoll.Allowed, 1);
        }

        private int I32(int offset) => BitConverter.ToInt32(_object, offset);
        private long I64(int offset) => BitConverter.ToInt64(_object, offset);

        // After the game's own step of a playing cutscene.
        private void AfterStep(long player)
        {
            var c = _config;
            if (!_ready || _unloading || c == null) return;
            if (!c.Enabled) { _demo.Forget(); _hint = null; return; }
            if (Mem.Ptr(_exe + GameCode.PlayerObjectRva) != player) { WriteOnce("player", "the step ran for another object than the cutscene player; ignored"); return; }
            if (!Mem.ReadBytes(player, _object, ObjectSize)) { _hint = null; return; }

            long now = Environment.TickCount64;
            long timeline = I64(OTimeline);
            bool alive = Timeline.Playing(timeline, out float frame);
            int state = I32(OState);
            if (state != SkipRules.StatePlaying)
            {
                // the game ended the cutscene in this very step
                if (frame > 0) _demo.LastFrame = frame;
                _hint = null;
                return;
            }

            int entryId = I32(OEntryId);
            long list = I64(OList);
            if (_demo.Begin(timeline, entryId, frame, Volatile.Read(ref _leftCount)))
            {
                // looked at again for every cutscene: the other mod may have been loaded after this one
                if (GameCode.OtherSkipModFound(_exe)) { SwitchOff(GameCode.OtherSkipMod); return; }
                StartScene(player, entryId, list, c, now);
            }
            _demo.Steps++;
            _demo.LastFrame = frame;
            _demo.Total = I32(OTotal);
            if (_demo.MovedTo > 0) MoveOn(timeline, frame);

            var v = new DemoView
            {
                State = state, TimelineAlive = alive, Frame = frame, Total = _demo.Total, DemoId = _demo.DemoId, Unresolved = _demo.Unresolved, Skipped = _demo.Skipped,
                Kind = _scene.Kind, KindValue = _scene.KindValue,
                Replay = _object[OReplay], Stopping = _object[OStopping], Closing = _object[OClosing], Closing2 = _object[OClosing2],
                Voted = _object[OVoted], Fading = _object[OFading],
            };
            v.GameSkips = alive && _gameSkips((nint)player) != 0;
            if (SkipRules.IsStaffRoll(v.DemoId))
            {
                v.RollKnown = _leaveRoll != null;
                if (StaffRoll.MoviePlays(_exe)) _movieSteps++;
                v.MovieSteps = _movieSteps;
            }
            if (v.DemoId == SkipRules.CartScene && !v.Skipped)
            {
                v.CartKnown = _startMotion != null;
                // not searched for any longer than ten seconds: a search that finds nothing goes through every unit of the map
                v.CartReady = v.CartKnown && (_cart != 0 || frame <= _demo.FirstFrame + SkipRules.CartGiveUp) && Cart.Ready(_exe, ref _cart);
            }
            ReadPlace(ref v);
            ReadMoment(ref v);
            if (_record != null) UpdateRecord(v);

            var why = SkipRules.CheckScene(v, c.BlockedDemoIds, c.BlockedQuestIds);
            if (why == Why.Ready) why = SkipRules.CheckMoment(v, c.MinFrames, c.FatalisMinFrames);
            if (why != _demo.Reason || _demo.Steps == 1)
            {
                _demo.Reason = why;
                if (why != Why.AlreadySkipped) _last = new LastScene { Id = v.DemoId, Why = why };
                Write($"cutscene {v.DemoId} (#{_demo.Number}): frame {frame:0.0} of {v.Total}: {why} - {Texts.Reason(why, false)}" +
                      (why == Why.Unresolved ? $" ({v.Unresolved ?? "no number"})" : "") +
                      (why == Why.SpecialMode ? $" (replay {v.Replay}, stopping {v.Stopping}, closing {v.Closing}/{v.Closing2}, voted {v.Voted}, fading {v.Fading})" : ""));
            }
            // the game's own skip works here: not even the button is looked at
            if (why == Why.GameHandles) { _demo.Pressed = false; _hint = null; return; }

            bool down = _commandPressed(SkipCommand) != 0;
            if (_demo.Feed(down && !v.InputClosed))
            {
                _presses++;
                Write($"cutscene {v.DemoId} (#{_demo.Number}): skip button pressed at frame {frame:0.0} of {v.Total}{(why != Why.Ready && SkipRules.OnlyWaits(why) ? $", kept until it is possible ({why})" : "")}");
            }
            if (_demo.Pressed && !SkipRules.OnlyWaits(why))
            {
                _demo.Pressed = false;
                _refusals++;
                _demo.RefusedAt = now;
                Write($"cutscene {v.DemoId} (#{_demo.Number}): the press did nothing here ({why})");
            }

            if (why == Why.Ready && (c.AutoSkip || _demo.Pressed)) { SkipScene(player, entryId, list, timeline, v, now); return; }
            UpdateHint(c, why, now);
        }

        // for the rest of the session: the hook only passes through from here on
        private void SwitchOff(string reason)
        {
            _offReason = reason;
            _ready = false;
            _hint = null;
            WriteRecord();
            Write("OFF: " + reason);
            Warn("OFF, nothing is changed: " + reason);
        }

        // quest, stage and open windows
        private void ReadPlace(ref DemoView v)
        {
            void Missing(ref DemoView d, string what) => d.Unresolved ??= what + " could not be read";
            long quest = Mem.Ptr(_exe + GameCode.QuestRva);
            if (quest == 0 || !Mem.Read(quest + QuestId, out v.QuestId) || !Mem.Read(quest + QuestActive, out int active)) Missing(ref v, "the quest");
            else v.QuestActive = active != -1;
            long area = Mem.Ptr(_exe + GameCode.AreaRva);
            if (area == 0 || !Mem.Read(area + AreaStage, out v.Stage)) Missing(ref v, "the stage");
            else if (v.Stage <= 0) v.Unresolved ??= "no stage is loaded";
            long system = Mem.Ptr(_exe + GameCode.SystemRva);
            v.InputClosed = system == 0 || !Mem.Read(system + SkipInputClosed, out byte closed) || closed != 0 || !Mem.Read(system + MessageOpen, out byte message) || message != 0;
        }

        // is the scene prepared? What cannot be read counts as "not yet".
        private void ReadMoment(ref DemoView v)
        {
            long textures = Mem.Ptr(_exe + GameCode.TextureObjectRva);
            v.Loaded = textures != 0 && Mem.Read(textures + SceneLoaded, out byte loaded) && loaded == 1;
        }

        private void UpdateHint(Config c, Why why, long now)
        {
            string hint = null;
            if (c.ShowHint && !c.AutoSkip && why != Why.InputClosed && SkipRules.OnlyWaits(why))
            {
                if (_demo.HintSince == 0) _demo.HintSince = now;
                if (_demo.Pressed) hint = Texts.Waiting(false);
                else if (now - _demo.HintSince < HintMs) hint = _hintText;
            }
            // the button was pressed in a cutscene that stays: say so for a moment
            else if (c.ShowHint && _demo.RefusedAt != 0 && now - _demo.RefusedAt < RefusedMs && SkipRules.NeverSkipped(why)) hint = Texts.Refused(why, false);
            Volatile.Write(ref _hintTick, now);
            _hint = hint;
        }

        // The first step of a cutscene: which one it is, from the game's own list. The number is taken from the list and must be
        // the same as the one the game's own function gives, otherwise the scene is left alone.
        private void StartScene(long player, int entryId, long list, Config c, long now)
        {
            _demos++;
            _cart = 0;                                         // looked for anew in every scene
            _movieSteps = _demo.FirstFrame > SkipRules.MovieHasPlayed ? SkipRules.MovieFrames : 0;
            _demo.Unresolved = Resolve(player, entryId, list, out _scene);
            _demo.DemoId = _demo.Unresolved == null ? _scene.DemoId : 0;
            uint pad = PadMask();
            _hintText = Texts.Hint(false, SkipKey(), Texts.PadName(pad, false));
            if (!_log.IsOpen) { DropRecord(); return; }
            NewRecord(entryId, now);
            Write($"cutscene {_demo.DemoId} (#{_demo.Number}) started: entry {entryId}{(_demo.Unresolved == null ? "" : $" NOT resolved: {_demo.Unresolved}")}, frame {_demo.FirstFrame:0.0} of {I32(OTotal)}, " +
                  $"{Place()}; skip button: pad mask 0x{pad:X} ({Texts.PadName(pad, false) ?? "-"}), key codes {KeyText()}; thread {Mem.GetCurrentThreadId()}");
        }

        // null = found, otherwise why the scene is not known for sure
        private string Resolve(long player, int entryId, long list, out SceneEntry e)
        {
            e = default;
            if (list == 0) return "no list of scenes";
            // the list must look like an object of the game before the game's function is called with it
            if (!Mem.Read(list, out long type) || type < _exe || type >= _exeEnd) return "the list of scenes is not readable";
            if (!SceneList.Find(list, entryId, _entryBuffer, out e)) return "not in the list of scenes";
            if (e.DemoId <= 0) return $"number {e.DemoId}";
            int number = _sceneNumber((nint)player);
            return number == e.DemoId ? null : $"the list says {e.DemoId}, the game says {number}";
        }

        // Moves the cutscene to its last second and silences what it was playing. The game does the rest.
        private void SkipScene(long player, int entryId, long list, long timeline, in DemoView v, long now)
        {
            bool auto = !_demo.Pressed;
            _demo.Pressed = false;
            _demo.Skipped = true;                              // once per cutscene, whatever happens below
            _hint = null;
            var problem = Resolve(player, entryId, list, out var e);
            if (problem == null && e.DemoId != v.DemoId) problem = $"it is {e.DemoId} now";
            if (problem == null && !StillPlaying(player)) problem = "it is not playing any more";
            if (problem == null && SkipRules.IsStaffRoll(v.DemoId)) { LeaveRoll(player, timeline, v, auto, now); return; }
            float to = SkipRules.LastSecond(v.Total);
            bool cart = v.DemoId == SkipRules.CartScene;
            if (problem == null && cart && !Cart.Ready(_exe, ref _cart)) problem = "the cart is not ready any more";
            if (problem == null)
            {
                foreach (float stop in Timeline.Stops(timeline, v.Frame, to)) _demo.Path.Enqueue(stop);
                _demo.Path.Enqueue(to);
                _demo.MovedTo = _demo.Path.Dequeue();
                if (!Timeline.MoveTo(timeline, _demo.MovedTo)) problem = "its play position could not be changed";
            }
            if (problem != null) { _demo.MovedTo = 0; _demo.Path.Clear(); Write($"cutscene {v.DemoId} (#{_demo.Number}): left alone at the last moment: {problem}"); return; }
            int id = e.DemoId;
            string how = auto ? "auto skip" : "button";
            Write($"cutscene {id} (#{_demo.Number}): moved from frame {v.Frame:0.0} to {to:0} of {v.Total} ({how}), stops on the way {_demo.Path.Count}; {Place()}, thread {Mem.GetCurrentThreadId()}");
            if (cart) Write($"cart {Cart.Tell(_exe, _cart)}:" + Cart.Move(_exe, _cart, to - v.Frame, _startMotion));

            var sound = new TimelineSound.Result();
            int stopped = 0;
            long sounds = Mem.Ptr(_exe + GameCode.SoundObjectRva);
            if (sounds != 0)
            {
                if (SkipRules.HasSkipSound(id)) _skipSound((nint)sounds, id);
                sound = TimelineSound.Collect(timeline, _exe + GameCode.SoundTriggerTypeRva, SkipRules.MusicToStop(id), _sounds);   // every lock is released again here
                foreach (uint one in _sounds) { _stopEvent((nint)sounds, (nint)sounds, one, SoundFadeMs); stopped++; }
            }
            _soundsStopped += stopped;
            CountSkip(id, auto, now);
            RecordSkip($"skipped by this mod at frame {v.Frame:0.0} ({how})", sound, sounds == 0 ? -1 : stopped, now);
            Write($"cutscene {id} (#{_demo.Number}): sounds stopped {stopped} (own music {sound.OwnMusic}), music left {sound.MusicLeft} (from {sound.Units} units, not readable {sound.NotReadable}), already seen={Tri(IsSeen(id))}");
            Info($"cutscene {id} skipped at frame {v.Frame:0} of {v.Total}");
        }

        private void CountSkip(int id, bool auto, long now)
        {
            _skips++;
            if (auto) _autoSkips++;
            _skipDemo = id;
            _afterActions = 0;
            _cartTold = null;
            Volatile.Write(ref _afterUntil, now + AfterMs);
            Volatile.Write(ref _skipTick, now);                // from here on OnUpdate watches it close
            _last = new LastScene { Id = id, Why = Why.AlreadySkipped, Skipped = true };
        }

        // A staff roll is left in the game's own way: its request sets the mark and stops all sounds. The game fades the picture out,
        // moves the scene to its end and goes on with the ending.
        private void LeaveRoll(long player, long timeline, in DemoView v, bool auto, long now)
        {
            bool done = Mem.WriteByte(player + StaffRoll.Allowed, 1);
            if (done)
            {
                _leaveRoll((nint)player);
                done = Mem.Read(player + StaffRoll.Leave, out byte leave) && leave != 0;
                if (!done) Mem.WriteByte(player + StaffRoll.Allowed, 0);
            }
            if (!done) { Write($"cutscene {v.DemoId} (#{_demo.Number}): left alone at the last moment: the game did not take the request"); return; }
            _rollTimeline = timeline;
            CountSkip(v.DemoId, auto, now);
            string how = auto ? "auto skip" : "button";
            RecordSkip($"staff roll left at frame {v.Frame:0.0} ({how})", default, -1, now);
            Write($"cutscene {v.DemoId} (#{_demo.Number}): staff roll left at frame {v.Frame:0.0} of {v.Total} ({how}), the movie has played for {v.MovieSteps} frames; {Place()}, thread {Mem.GetCurrentThreadId()}");
            Info($"staff roll {v.DemoId} left at frame {v.Frame:0} of {v.Total}");
        }

        // The step after a move: has the scene gone there? Then on to the next stop, if there is one.
        private void MoveOn(long timeline, float frame)
        {
            bool there = frame >= _demo.MovedTo;
            float next = there && _demo.Path.Count > 0 ? _demo.Path.Dequeue() : 0;
            // a stop that the scene has passed by itself in the meantime needs no move: the game comes to it in its next frame
            if (next > 0 && (frame >= next || Timeline.MoveTo(timeline, next))) { _demo.MovedTo = next; return; }
            Write($"cutscene {_demo.DemoId} (#{_demo.Number}): one step after the skip: frame {frame:0.0} of {_demo.Total}" +
                  (next > 0 ? $", NOT MOVED on to {next:0}" : there ? "" : $", NOT MOVED (expected {_demo.MovedTo:0} or more)"));
            _demo.MovedTo = 0;
            _demo.Path.Clear();
        }

        private static bool StillPlaying(long player) => Mem.Read(player + OState, out int state) && state == SkipRules.StatePlaying;

        // ---------- small reads ----------
        // the data of the save slot in use, 0 = not readable
        private long SaveOfPlayer()
        {
            long save = Mem.Ptr(_exe + GameCode.SaveRva);
            if (save == 0 || !Mem.Read(save + SaveSlot, out int slot) || slot < 0 || slot > 9) return 0;
            long data = Mem.Ptr(save + SaveData);
            return data == 0 ? 0 : data + (long)slot * SaveSlotSize;
        }

        // the save's list of seen cutscenes, for the log (null = could not be read)
        private bool? IsSeen(int demoId)
        {
            long data = SaveOfPlayer();
            var seen = new byte[SeenCount * 4];
            if (data == 0 || !Mem.ReadBytes(data + SeenList, seen, seen.Length)) return null;
            for (int i = 0; i < SeenCount; i++) if (BitConverter.ToInt32(seen, i * 4) == demoId) return true;
            return false;
        }

        private static string Tri(bool? b) => b == null ? "unknown" : b.Value ? "yes" : "no";

        private int Stage()
        {
            long area = Mem.Ptr(_exe + GameCode.AreaRva);
            return area != 0 && Mem.Read(area + AreaStage, out int s) ? s : -1;
        }

        private string Place()
        {
            long quest = Mem.Ptr(_exe + GameCode.QuestRva);
            string q = "quest not readable";
            if (quest != 0 && Mem.Read(quest + QuestId, out int id) && Mem.Read(quest + QuestActive, out int active)) q = $"quest {id} ({(active != -1 ? "active" : "not active")})";
            long save = SaveOfPlayer(), area = Mem.Ptr(_exe + GameCode.AreaRva);
            string story = save != 0 && Mem.Read(save + StoryProgress, out uint s) ? s.ToString() : "?";
            return $"stage {Stage()}{(area != 0 && Mem.Read(area + AreaHub, out byte hub) && hub != 0 ? " (hub)" : "")}, {q}, story {story}";
        }

        // the buttons of the skip command, as the game has them right now
        private uint PadMask()
        {
            long pads = Mem.Ptr(_exe + GameCode.PadRva);
            return pads != 0 && Mem.Read(pads + PadMasks + SkipCommand * 4, out uint mask) ? mask : 0;
        }

        private List<int> KeyCodesOfSkip()
        {
            var codes = new List<int>();
            long at = Mem.Ptr(_exe + GameCode.KeyboardRva);
            if (at == 0) return codes;
            at += KeyCodes + SkipCommand * KeyCodeSize;
            if (!Mem.Read(at + KeyCodeCount, out long count) || count < 0 || count > 4) return codes;
            for (int i = 0; i < count; i++) if (Mem.Read(at + i * 4, out int code)) codes.Add(code);
            return codes;
        }

        private string SkipKey() => KeyCodesOfSkip().Select(Texts.KeyName).FirstOrDefault(n => n != null);

        private string KeyText()
        {
            var codes = KeyCodesOfSkip();
            return codes.Count == 0 ? "none" : string.Join(" ", codes.Select(k => $"0x{k:X}={Texts.KeyName(k) ?? "?"}"));
        }

        // ---------- one line per scene, only for the log ----------
        private sealed class SceneRecord
        {
            internal int Number, EntryId;
            internal string Known, Place, Events, Result;
            internal SceneEntry Entry;
            internal bool? Seen;
            internal float First, Last, LoadedAt = -1;
            internal bool LoadedAtStart;
            internal int Total, Presses, Units = -1, Stopped = -1, OwnMusic, Music = -1;
            internal Why Why;
            internal long Start;
            internal readonly System.Text.StringBuilder States = new();
        }

        private readonly object _recordLock = new();
        private volatile SceneRecord _record;                  // null = no scene is followed (or the log is off)

        private void DropRecord() { lock (_recordLock) _record = null; }

        private void NewRecord(int entryId, long now)
        {
            WriteRecord();                                     // a scene that follows another one directly
            var events = _demo.DemoId > 0 ? SkipEvents(_demo.DemoId) : (null, null);
            var r = new SceneRecord
            {
                Number = _demo.Number, EntryId = entryId, Known = _demo.Unresolved, Entry = _scene, Place = Place(), Seen = _demo.DemoId > 0 ? IsSeen(_demo.DemoId) : null,
                Events = Tri(events.Scene) + "/" + Tri(events.Music), First = _demo.FirstFrame, Last = _demo.FirstFrame, Start = now,
            };
            lock (_recordLock) _record = r;
        }

        private void UpdateRecord(in DemoView v)
        {
            var r = _record;
            if (r == null) return;
            r.Last = v.Frame; r.Total = v.Total; r.Presses = _demo.Presses; r.Why = _demo.Reason;
            if (v.Loaded && r.LoadedAt < 0) { r.LoadedAt = v.Frame; r.LoadedAtStart = _demo.Steps == 1; }
        }

        private void RecordSkip(string result, TimelineSound.Result sound, int stopped, long now)
        {
            var r = _record;
            if (r == null) return;
            r.Result = result; r.Units = sound.Units; r.Stopped = stopped; r.OwnMusic = sound.OwnMusic; r.Music = sound.MusicLeft;
            lock (_recordLock) r.States.Append($" skip@{now - r.Start}");
        }

        private void RecordState(int state, long now)
        {
            lock (_recordLock) { var r = _record; r?.States.Append($" {state}@{now - r.Start}"); }
        }

        private void WriteRecord()
        {
            SceneRecord r;
            lock (_recordLock) { r = _record; _record = null; }
            if (r == null) return;
            var e = r.Entry;
            Write($"SCENE #{r.Number}: demo {(r.Known == null ? e.DemoId : 0)}{(r.Known == null ? "" : $" (NOT resolved: {r.Known})")}, entry {r.EntryId}, type {e.Type}, kind {e.Kind}, value {e.KindValue}, linked {e.Linked}, flag {e.Flag}, " +
                  $"options {e.Option0}/{e.PlayAgain}/{e.Option2}/{e.Option3}, entry fade {e.Fade}; {r.Place}, seen before={Tri(r.Seen)}; frames {r.First:0}-{r.Last:0} of {r.Total}, " +
                  $"loaded {(r.LoadedAt < 0 ? "never" : r.LoadedAtStart ? "from the start" : $"at {r.LoadedAt:0}")}, stop events {r.Events}, " +
                  $"sound units {(r.Units < 0 ? "-" : r.Units)}, sounds stopped {(r.Stopped < 0 ? "-" : $"{r.Stopped} (own music {r.OwnMusic})")}, music left {(r.Music < 0 ? "-" : r.Music)}, presses {r.Presses}, last reason {r.Why}; " +
                  $"{r.Result ?? "not skipped by this mod"}; states (ms){r.States}");
        }

        // Does the game have sound events of its own for skipping this scene, and for its music? null = could not be asked
        private (bool? Scene, bool? Music) SkipEvents(int demoId)
        {
            bool? Has(long names, string name)
            {
                if (names < 0x10000 || !Mem.Read(names + 0x10, out uint count) || count == 0 || count > 64 || Mem.Ptr(names + 0x20) == 0) return null;
                var text = System.Text.Encoding.ASCII.GetBytes(name + "\0");
                fixed (byte* p = text) return _hasEvent((nint)names, p, -1) != 0;
            }
            long sound = Mem.Ptr(_exe + GameCode.SoundObjectRva), music = Mem.Ptr(_exe + GameCode.MusicObjectRva);
            string stem = "STOP_EVCSKIP_EVC" + demoId.ToString("0000", System.Globalization.CultureInfo.InvariantCulture);
            return (sound == 0 ? null : Has(sound + SoundNames, stem), music == 0 ? null : Has(music + MusicNames, stem + "_BGM"));
        }

        // the scenes of every list the game loads (one per quest and per hub story step)
        private readonly byte[] _listBuffer = new byte[SceneEntry.Size];
        private (long List, int Count, int First, int Quest) _loggedList;

        private void LogSceneList(long player)
        {
            long list = Mem.Ptr(player + OList);
            int n = SceneList.Length(list);
            if (n == 0 || !SceneList.Read(list, 0, _listBuffer, out var e)) { if (list == 0) _loggedList = default; return; }
            long quest = Mem.Ptr(_exe + GameCode.QuestRva);
            int id = quest != 0 && Mem.Read(quest + QuestId, out int q) ? q : 0;
            var now = (list, n, e.DemoId, id);
            if (now == _loggedList) return;
            _loggedList = now;
            Write($"LIST of scenes: {n} entries; {Place()}");
            for (int i = 0; i < n && i < 200; i++)
                if (SceneList.Read(list, i, _listBuffer, out e))
                    Write($"  LIST entry {e.EntryId}: demo {e.DemoId}, type {e.Type}, kind {e.Kind}, value {e.KindValue}, linked {e.Linked}, fade {e.Fade}, flag {e.Flag}, options {e.Option0}/{e.PlayAgain}/{e.Option2}/{e.Option3}, timeline {(e.Timeline != 0 ? "loaded" : "-")}");
        }

        // ---------- every frame ----------
        private int _lastState = -1, _lastStage = -1;
        private string _cartTold;
        private bool _updateThreadLogged;
        private long _logRetryAt;

        public void OnUpdate(float deltaTime)
        {
            EmbeddedModMenu.EmbeddedMenu.Update();
            try
            {
                Interlocked.Increment(ref _log.Frame);
                var c = _config;
                if (c == null || _unloading) return;
                long now = Environment.TickCount64;
                try { _walk?.Update(c, now); }
                catch (Exception e) { Error("walk", e); }
                if (c.Language != _languageSeen)               // a mod menu sets it: saved like a change made in the screen
                {
                    if (_languageSeen != null) Changed();
                    _languageSeen = c.Language;
                }
                long save = Volatile.Read(ref _saveAt);
                if (save != 0 && now >= save) SaveNow();
                if (c.WriteLog != _log.IsOpen && now >= _logRetryAt)
                {
                    if (c.WriteLog) { _logRetryAt = now + 60000; OpenLog(); Header(); }
                    else { WriteRecord(); Counters("log switched off"); _log.Close(); }
                }
                if (_ready) Watch(now);
            }
            catch (Exception e) { Error("update", e); }
        }

        // The state of the cutscene player between the steps: 0 idle, 2-4 starting, 5 playing, 6-7 closing, 8 next part.
        private void Watch(long now)
        {
            long player = Mem.Ptr(_exe + GameCode.PlayerObjectRva);
            if (player == 0 || !Mem.Read(player + OState, out int state)) return;
            if (!_updateThreadLogged && _log.IsOpen) { _updateThreadLogged = true; Write($"first update on thread {Mem.GetCurrentThreadId()}"); }
            if (state != SkipRules.StatePlaying)
            {
                Volatile.Write(ref _leftCount, unchecked(_leftCount + 1));
                _hint = null;
            }
            if (state != _lastState)
            {
                RecordState(state, now);
                Write($"state {_lastState} -> {state}{(state == 0 ? $"; {Place()}" : "")}");
                if (_lastState == SkipRules.StatePlaying) SceneLeft();
                _lastState = state;
                if (state == 0) WriteRecord();
            }
            if (_log.IsOpen) LogSceneList(player);

            long skipped = Volatile.Read(ref _skipTick);
            if (skipped != 0)
            {
                if (state is 0 or 1 or 2 or 3 or 4 or 8)
                {
                    Volatile.Write(ref _skipTick, 0);
                    _closed++;
                    Write($"cutscene {_skipDemo}: closed {now - skipped} ms after the skip (state {state})");
                }
                else if (now - skipped > StuckMs)
                {
                    Volatile.Write(ref _skipTick, 0);
                    _stuck++;
                    Write($"cutscene {_skipDemo}: NOT closed {StuckMs / 1000} s after the skip, state {state}");
                    Warn($"cutscene {_skipDemo} did not close within {StuckMs / 1000} seconds after it was skipped. Add {_skipDemo} to BlockedDemoIds to watch it from now on.");
                }
            }
            if (_log.IsOpen && now < Volatile.Read(ref _afterUntil))
            {
                int stage = Stage();
                if (stage != _lastStage) { Write($"after the skip of {_skipDemo}: stage {_lastStage} -> {stage}"); _lastStage = stage; }
                if (_skipDemo == SkipRules.CartScene)
                {
                    string cart = Cart.Tell(_exe, _cart);
                    if (cart != _cartTold) { Write($"after the skip of {_skipDemo}: cart {_cartTold ?? "-"} -> {cart}"); _cartTold = cart; }
                }
            }
            else if (_log.IsOpen) _lastStage = Stage();
        }

        // the playing state was left
        private void SceneLeft()
        {
            if (!_demo.Skipped && _demo.Steps > 0 && _config.Enabled)
            {
                bool played = _demo.Total > 0 && _demo.LastFrame >= _demo.Total - 2;
                if (played) _playedOut++; else _gameEnded++;
                Write($"cutscene {_demo.DemoId} (#{_demo.Number}) {(played ? "played to its end" : "was ended by the game (its own skip, or it was cut)")}: last frame {_demo.LastFrame:0.0} of {_demo.Total}, {_demo.Presses} press(es), last reason {_demo.Reason}");
            }
            Counters("so far");
        }

        private void Counters(string when) =>
            Write($"{when}: {_walk?.Counters()}; cutscenes {_demos}, skipped by this mod {_skips} (auto {_autoSkips}), closed cleanly {_closed}, not closed {_stuck}, played to the end {_playedOut}, ended by the game {_gameEnded}, presses {_presses}, presses that did nothing {_refusals}, sounds stopped {_soundsStopped}");

        // ---------- events, only for the log ----------
        public void OnPlayerAction(Player player, ref ActionInfo action)
        {
            try
            {
                if (!_log.IsOpen || _afterActions >= 3 || Environment.TickCount64 >= Volatile.Read(ref _afterUntil)) return;
                if (player == null || player.Instance != (Player.MainPlayer?.Instance ?? 0)) return;
                _afterActions++;
                Write($"after the skip of {_skipDemo}: hunter action {action.ActionSet}:{action.ActionId}");
            }
            catch (Exception e) { Error("player action", e); }
        }

        public void OnQuestEnter(int questId) => Write($"quest {questId} entered");
        public void OnQuestComplete(int questId) => Write($"quest {questId} complete");
        public void OnQuestFail(int questId) => Write($"quest {questId} failed");
        public void OnQuestLeave(int questId) => Write($"quest {questId} left");

        // ---------- hint (render thread) ----------
        public void OnImGuiFreeRender()
        {
            EmbeddedModMenu.EmbeddedMenu.Draw();
            long tick = Environment.TickCount64;
            var s = tick - Volatile.Read(ref _hintTick) > 500 ? null : _hint;
            s ??= _walk?.HintNow(tick);
            if (s == null || _unloading) return;
            bool begun = false;
            try
            {
                ImGui.SetNextWindowPos(new Vector2(24, 24), ImGuiCond.Always);
                ImGui.SetNextWindowBgAlpha(0.5f);
                begun = true;
                if (ImGui.Begin("###SkipCutscenesHint", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoInputs |
                                ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings))
                    ImGui.TextUnformatted(s);
            }
            catch (Exception e) { Error("hint", e); }
            finally
            {
                if (begun) { try { ImGui.End(); } catch { } }
            }
        }

        // ---------- settings screen (render thread, drawn inside the window of the loader's menu) ----------
        private sealed class IdBox { internal string Text, Note; internal List<int> Of; }
        private readonly IdBox _demoBox = new(), _questBox = new();

        // A line with numbers. Returns the new list when the player has finished editing, otherwise null. The list in use is
        // replaced as a whole, never changed in place: the game's thread may be reading it.
        private static List<int> EditIds(IdBox box, List<int> ids, string title, string help, string key, string notNumber)
        {
            if (box.Text == null || !ReferenceEquals(box.Of, ids)) { box.Of = ids; box.Text = string.Join(", ", ids ?? new List<int>()); }
            ImGui.TextUnformatted(title);
            Ui.Help(help);
            ImGui.SetNextItemWidth(-1f);
            ImGui.InputText(key, ref box.Text, 2000);
            List<int> changed = null;
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                changed = SkipRules.ParseIds(box.Text, out var bad);
                box.Text = null;
                box.Note = bad.Count == 0 ? null : notNumber + string.Join(" ", bad.Take(5));
            }
            Ui.Warn(box.Note);
            return changed;
        }

        public void OnImGuiRender()
        {
            var c = _config;
            if (c == null || _unloading) return;
            try
            {
                bool ja = Texts.Ja(c.Language);
                string L(string en, string jaText) => ja ? jaText : en;

                bool b = c.Enabled;
                if (!Ui.InMenu && Ui.Check("sc_enabled", Ui.Enabled(ja), ref b)) { c.Enabled = b; Changed(); }
                if (_ready) Ui.Note(L("Button: ", "ボタン：") + ButtonText(ja) + L(". Jumps to the last second of the cutscene.", "。ムービーの最後の 1 秒まで早送りします。"));
                else Ui.Warn(L("Off: ", "止まっています：") + _offReason);
                ImGui.Spacing();

                b = c.AutoSkip;
                if (Ui.Check("sc_auto", L("Skip without the button", "ボタンなしで飛ばす"), ref b,
                             L("Skips as soon as it can. Cutscenes the game itself lets you skip still need the button.", "飛ばせるようになったら、すぐ飛ばします。ゲームでも飛ばせるムービーは、いつもどおりボタンで飛ばします。")))
                { c.AutoSkip = b; Changed(); }
                b = c.ShowHint;
                if (Ui.Check("sc_hint", L("Show a hint", "案内を出す"), ref b,
                             L("A small line on the screen while a cutscene can be skipped.", "ムービーを飛ばせる間、画面に小さく出します。")))
                { c.ShowHint = b; Changed(); }

                WalkSettings(c, ja);

                ImGui.Spacing();
                if (Ui.Fold("sc_advanced", Ui.Advanced(ja)))
                {
                    int n = c.MinFrames;
                    if (Seconds("sc_min", L("Earliest skip", "飛ばせるまでの時間"), ref n, SkipRules.MinFramesDefault, ja,
                                L("Raise it when a skip causes trouble.", "飛ばして困ったことが起きるときに増やします。"))) { c.MinFrames = n; Changed(); }
                    n = c.FatalisMinFrames;
                    if (Seconds("sc_long", L("Earliest skip, Fatalis", "飛ばせるまで：ミラボレアス"), ref n, SkipRules.LongFramesDefault, ja,
                                L("For the two Fatalis quests. The longer of the two times counts there.", "ミラボレアスの 2 つのクエストで使います。2 つのうち長いほうが効きます。"))) { c.FatalisMinFrames = n; Changed(); }

                    string bad = L("Not a number, ignored: ", "番号ではないので無視しました：");
                    var ids = EditIds(_demoBox, c.BlockedDemoIds, L("Cutscenes never skipped", "飛ばさないムービーの番号"),
                                      L("Add the number of a cutscene that causes trouble. Empty at first.", "困ったことが起きるムービーの番号を足します。初めは空です。"), "###sc_ids", bad);
                    if (ids != null) { c.BlockedDemoIds = ids; Changed(); }
                    ids = EditIds(_questBox, c.BlockedQuestIds, L("Quests without skipping", "ムービーを飛ばさないクエストの番号"),
                                  L("In these quests no cutscene is skipped. Empty at first.", "これらのクエストでは、ムービーを飛ばしません。初めは空です。"), "###sc_quests", bad);
                    if (ids != null) { c.BlockedQuestIds = ids; Changed(); }
                    var last = _last;
                    if (last != null) Ui.Note(L("Last cutscene: ", "最後のムービー：") + last.Id + ", " + (last.Skipped ? L("skipped", "飛ばしました") : Texts.Reason(last.Why, ja)));
                    b = c.WriteLog;
                    if (Ui.Check("sc_log", Ui.LogLabel(ja), ref b, Ui.LogHelp(ja))) { c.WriteLog = b; Changed(); }
                }
                ImGui.Spacing();
                if (Ui.Reset(ja))
                {
                    var d = new Config();
                    (c.AutoSkip, c.ShowHint, c.MinFrames, c.FatalisMinFrames) = (d.AutoSkip, d.ShowHint, d.MinFrames, d.FatalisMinFrames);
                    (c.BlockedDemoIds, c.BlockedQuestIds) = (d.BlockedDemoIds, d.BlockedQuestIds);
                    (c.FastForward, c.FastForwardSpeed, c.FastForwardKeys, c.FastForwardButtons, c.RunInWalks) = (d.FastForward, d.FastForwardSpeed, d.FastForwardKeys, d.FastForwardButtons, d.RunInWalks);
                    Changed();
                }
                if (_saveBroken) Ui.Warn(L("The settings file could not be read or written, so changes are lost when you close the game.",
                                           "設定ファイルを読み書きできなかったので、変えた所はゲームを閉じるまでです。"));
            }
            catch (Exception e) { Error("settings screen", e); }
        }

        private void WalkSettings(Config c, bool ja)
        {
            string L(string en, string jaText) => ja ? jaText : en;
            var walk = _walk;
            bool speed = walk != null && walk.CanSpeed, run = walk != null && walk.CanRun;
            ImGui.Spacing();
            ImGui.SeparatorText(L("Guided walks and conversations", "案内で歩く場面と会話"));
            bool b = c.FastForward;
            if (Ui.Check("sc_fast", L("Fast forward, on/off with ", "早送り。押すたびにオン・オフ：") + Walk.ButtonText(c), ref b,
                         L("Press the button briefly in a guided walk or a conversation. It stays on for the next ones until you press again in such a scene. The whole game runs faster and the lines go on by themselves. Questions are not answered. Off while other hunters are in the quest.",
                           "案内で歩く場面や会話で、ボタンを短く押します。そういう場面でもう一度押すまで、オンのままです。ゲーム全体を速くし、セリフも自動で進めます。質問には答えません。ほかのハンターがいるクエストでは働きません。"), speed))
            { c.FastForward = b; Changed(); }
            float s = WalkRules.ClampSpeed(c.FastForwardSpeed);
            if (Ui.Slider("sc_speed", L("Speed", "速さ"), ref s, WalkRules.SpeedLow, WalkRules.SpeedHigh, "x%.1f", Ui.Default(ja, "x3"),
                          L("Less when the game runs at a low frame rate: at most x3 at 60 fps, x1.5 at 30 fps.", "フレームレートが低いと遅くなります（60 fps で 3 倍、30 fps で 1.5 倍まで）。")))
            { c.FastForwardSpeed = WalkRules.ClampSpeed(s); Changed(); }
            b = c.RunInWalks;
            if (Ui.Check("sc_run", L("Run in guided walks", "歩かされる場面でも走れる"), ref b,
                         L("The guide still walks, so you may have to wait for them.", "案内役は歩いたままなので、待つことがあります。"), run))
            { c.RunInWalks = b; Changed(); }
            if (!speed || !run) Ui.Warn(L("Not everything works here: the game's code is not as expected.", "ゲームの処理がいつもと違うので、使えないものがあります。"));
            if (walk?.BadNames != null) Ui.Warn(L("Unknown button: ", "知らないボタンの名前：") + walk.BadNames);
        }

        // a number of frames (60 = 1 second); the slider works in seconds, in steps of half a second
        private static bool Seconds(string id, string label, ref int frames, int normal, bool ja, string help)
        {
            float s = SkipRules.ClampMinFrames(frames) / 60f;
            string unit = ja ? " 秒" : " s", usual = (normal / 60f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + unit;
            if (!Ui.Slider(id, label, ref s, SkipRules.MinFramesLow / 60f, SkipRules.MinFramesHigh / 60f, "%.1f" + unit, Ui.Default(ja, usual), help)) return false;
            frames = SkipRules.ClampMinFrames((int)MathF.Round(s * 2f) * 30);
            return true;
        }

        // read once a second, not on every drawn frame
        private string _buttonText;
        private long _buttonAt;
        private string ButtonText(bool ja)
        {
            long now = Environment.TickCount64;
            if (_buttonText == null || now >= _buttonAt)
            {
                _buttonAt = now + 1000;
                string key = SkipKey(), pad = Texts.PadName(PadMask(), ja);
                _buttonText = key == null && pad == null ? L2(ja, "keyboard X, START (Options, Menu)", "キーボードの X、START（Options、Menu）") : key != null && pad != null ? key + " / " + pad : key ?? pad;
            }
            return _buttonText;
        }
        private static string L2(bool ja, string en, string jaText) => ja ? jaText : en;

        private void Changed() => Volatile.Write(ref _saveAt, Environment.TickCount64 + 1000);

        private void SaveNow()
        {
            Volatile.Write(ref _saveAt, 0);
            if (_saveBroken) return;
            try
            {
                ConfigManager.SaveConfig<Config>(this);
                Write("settings saved: " + Settings());
            }
            catch (Exception e) { Error("saving the settings", e); }
        }

        // SharpPluginLoader saves the cached config typed as IConfig when it unloads the plugin (Name and Version only).
        // It disposes the plugin's IDisposable fields first, so this guard saves the full file and takes it out of the cache.
        private sealed class ConfigGuard : IDisposable
        {
            private System.Action _a;
            public ConfigGuard(System.Action a) { _a = a; }
            public void Dispose() { var a = _a; _a = null; try { a?.Invoke(); } catch { } }
        }

        private ConfigGuard _configGuard;

        private void BeforeConfigUnload()
        {
            if (_unloading) return;
            _unloading = true;
            try { if (!_saveBroken) ConfigManager.SaveConfig<Config>(this); }
            catch (Exception e) { Write($"last save of SkipCutscenes.json failed: {e.Message}"); }
            try
            {
                var f = typeof(ConfigManager).GetField("Configs", BindingFlags.NonPublic | BindingFlags.Static);
                if (f?.GetValue(null) is IDictionary d)
                {
                    var key = Author + ":" + Name;
                    if (d.Contains(key)) d.Remove(key);
                }
            }
            catch { }
        }

        public void OnUnload()
        {
            EmbeddedModMenu.EmbeddedMenu.Detach();
            try { _configGuard?.Dispose(); } catch { }
            _unloading = true;
            _ready = false;
            _hint = null;
            try { _walk?.Remove(); } catch { }
            try { _stepHook?.Disable(); } catch { }
            try { WriteRecord(); Counters("unload, hook off"); } catch { }
            _log.Close();
        }

        // ---------- log ----------
        private void OpenLog()
        {
            var error = _log.Open(Path.Combine(_pluginDir, "logs"));
            if (error != null) Log.Warn($"[SkipCutscenes] could not open its own log file: {error}");
        }

        private string Settings()
        {
            var c = _config;
            return $"Enabled={c.Enabled} AutoSkip={c.AutoSkip} MinFrames={c.MinFrames} FatalisMinFrames={c.FatalisMinFrames} ShowHint={c.ShowHint} Language={c.Language} FastForward={c.FastForward} x{WalkRules.ClampSpeed(c.FastForwardSpeed)} [{Walk.ButtonText(c)}] RunInWalks={c.RunInWalks} " +
                   $"BlockedDemoIds=[{string.Join(",", c.BlockedDemoIds ?? new List<int>())}] BlockedQuestIds=[{string.Join(",", c.BlockedQuestIds ?? new List<int>())}]";
        }

        private void Header()
        {
            if (!_log.IsOpen) return;
            Write($"SkipCutscenes {Ver}, log started on thread {Mem.GetCurrentThreadId()}; {(_ready ? "ready" : "OFF: " + _offReason)}");
            Write("settings: " + Settings());
            Write("found:" + _code.Report);
        }

        private void Write(string text) => _log.Write(text);

        private static void Info(string text) { try { Log.Info("[SkipCutscenes] " + text); } catch { } }
        private static void Warn(string text) { try { Log.Warn("[SkipCutscenes] " + text); } catch { } }

        private readonly HashSet<string> _once = new();
        private void WriteOnce(string key, string text)
        {
            if (!_log.IsOpen) return;
            lock (_once) if (!_once.Add(key)) return;
            Write(text);
        }

        // unexpected errors: at most a few lines, so that an error on every frame cannot flood the logs
        private int _errors;
        private void Error(string where, Exception e)
        {
            int n = Interlocked.Increment(ref _errors);
            if (n <= 20) Write($"error in {where}: {e.GetType().Name}: {e.Message}");
            if (n > 4) return;
            try { Log.Error(n <= 3 ? $"[SkipCutscenes] error in {where}: {e.GetType().Name}: {e.Message}" : "[SkipCutscenes] further errors are not written here"); } catch { }
        }
    }
}
