// SkipCutscenes: safe memory access, the game code this mod uses (found by byte patterns and checked), and the own log file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SkipCutscenes
{
    // ---------- safe access to the own process ----------
    // An address that cannot be read or written gives false instead of an access violation.
    internal static unsafe class Mem
    {
        [DllImport("kernel32.dll", SetLastError = false)]
        private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
        [DllImport("kernel32.dll", SetLastError = false)]
        private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] internal static extern bool TryEnterCriticalSection(nint section);
        [DllImport("kernel32.dll")] internal static extern void LeaveCriticalSection(nint section);
        private static readonly IntPtr Self = new(-1); // GetCurrentProcess() pseudo handle

        internal static bool Plausible(long p) => p >= 0x10000 && p < 0x7FFF_FFFF_0000;

        internal static bool Read<T>(long address, out T value) where T : unmanaged
        {
            value = default;
            if (!Plausible(address)) return false;
            T v;
            if (!ReadProcessMemory(Self, new IntPtr(address), &v, sizeof(T), out var n) || n != sizeof(T)) return false;
            value = v;
            return true;
        }

        internal static bool ReadBytes(long address, byte[] buf, int length)
        {
            if (!Plausible(address) || length <= 0 || length > buf.Length) return false;
            fixed (byte* p = buf) return ReadProcessMemory(Self, new IntPtr(address), p, length, out var n) && n == length;
        }

        internal static bool WriteFloat(long address, float value) =>
            Plausible(address) && WriteProcessMemory(Self, new IntPtr(address), &value, sizeof(float), out var n) && n == sizeof(float);

        internal static bool WriteByte(long address, byte value) =>
            Plausible(address) && WriteProcessMemory(Self, new IntPtr(address), &value, 1, out var n) && n == 1;

        internal static bool WriteInt(long address, int value) =>
            Plausible(address) && WriteProcessMemory(Self, new IntPtr(address), &value, sizeof(int), out var n) && n == sizeof(int);

        // A pointer that is null, unreadable or impossible gives 0.
        internal static long Ptr(long address) => Read(address, out long v) && Plausible(v) && (v & 7) == 0 ? v : 0;

        // Is there exactly this text (plain characters, ended by a zero)?
        internal static bool IsText(long address, string text)
        {
            var buf = new byte[text.Length + 1];
            return ReadBytes(address, buf, buf.Length) && buf[^1] == 0 && Encoding.ASCII.GetString(buf, 0, text.Length) == text;
        }

        // Text of at most 48 plain characters.
        internal static string Text(long address)
        {
            var buf = new byte[48];
            int n = 0;
            while (n < buf.Length && Read(address + n, out byte c) && c >= 0x20 && c < 0x7F) buf[n++] = c;
            return n == 0 ? "?" : Encoding.ASCII.GetString(buf, 0, n);
        }
    }

    // ---------- the game code ----------
    // Everything is found from byte patterns that must match exactly once, on game build 421810 only. The step of a playing
    // cutscene contains the game's own skip, so the addresses of the functions and objects used here are read out of the
    // instructions of that skip and compared with the functions found by their own patterns. Any difference switches this mod
    // off as a whole.
    internal sealed class GameCode
    {
        internal const uint Stamp421810 = 0x66D13CB6;      // the exe's time stamp

        // the step of a playing cutscene: void(player object)
        internal const string StepPattern =
            "40 55 53 48 8D 6C 24 F8 48 81 EC 08 01 00 00 48 8B D9 0F 29 B4 24 F0 00 00 00 48 8B 0D ? ? ? ? 45 33 C0 33 D2 E8 ? ? ? ? " +
            "48 8B 05 ? ? ? ? BA 01 00 00 00 66 C7 80 1C D3 00 00 01 01";
        // the game's own answer to "can the player skip this scene?": bool(player object)
        internal const string GatePattern =
            "40 53 48 83 EC 20 48 8B D9 48 8B 0D ? ? ? ? E8 ? ? ? ? 3D 42 06 00 00 75 46 4C 8B 83 A0 00 00 00 48 8B CB 8B 53 5C E8";
        // the number of the cutscene that is playing: int(player object), -1 = none
        internal const string NumberPattern =
            "48 83 EC 28 80 B9 D3 04 00 00 00 74 0B 8B 81 D8 04 00 00 48 83 C4 28 C3 4C 8B 81 A0 00 00 00 8B 51 5C E8";
        // looks up a scene in the game's list (not called, only compared)
        internal const string FindPattern =
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 20 49 8B F8 8B EA 4D 85 C0 74 3C 49 8B 00 49 8B C8 FF 90 90 00 00 00 " +
            "33 DB 8B F0 85 C0 74 28 0F 1F 40 00 66 66 0F 1F 84 00 00 00 00 00 4C 8B 07 8B D3 48 8B CF 41 FF 90 88 00 00 00 39 68 08 74 08";
        // the sound part of the game's own skip: void(sound object, int cutscene number)
        internal const string SkipSoundPattern =
            "48 89 5C 24 08 57 48 83 EC 40 8B FA C6 44 24 20 00 48 8B D9 44 8B C2 48 8D 15 ? ? ? ? 48 8D 4C 24 20 E8 ? ? ? ? " +
            "48 8B 15 ? ? ? ? 48 8D 8B 40 05 00 00 45 33 C9 4C 8D 44 24 20 E8 ? ? ? ? 44 8B C7 48 8D 15 ? ? ? ? 48 8D 4C 24 20 E8 ? ? ? ? 48 8B 0D";
        // stops the newest sound of one event: void(sound object, object the sound belongs to, uint event id, float fade in ms)
        internal const string StopEventPattern =
            "48 89 5C 24 18 55 57 41 57 48 83 EC 30 4C 8B F9 0F 29 74 24 20 48 81 C1 10 01 00 00 0F 28 F3 41 8B F8 48 8B EA FF 15";
        // does a sound event of this name exist: bool(container, char* name, int -1). Only for the log.
        internal const string HasEventPattern =
            "44 8B 51 10 33 C0 45 85 D2 74 19 4C 8B 59 20 90 4D 8B 0C C3 49 8B 49 08 48 85 C9 75 0A FF C0 41 3B C2 72 EC 32 C0 C3 E9";
        // was a game command pressed on this frame: byte(int command). Three neighbours share these bytes, so this one is taken
        // from the call in the step and only compared here.
        internal const string PressedPattern =
            "40 53 48 83 EC 20 8B D9 8B D1 48 8B 0D ? ? ? ? 45 33 C0 E8 ? ? ? ? 84 C0 75 2A 48 8B 0D ? ? ? ? 8B D3 E8 ? ? ? ? 84 C0 75 18 " +
            "48 8B 0D ? ? ? ? 8B D3 E8 ? ? ? ? 84 C0 75 06 48 83 C4 20 5B C3 B0 01";

        // places inside the step
        internal const string QuestSitePattern =
            "48 8B 0D ? ? ? ? E8 ? ? ? ? 84 C0 74 17 48 8B 0D ? ? ? ? E8 ? ? ? ? 8B C8 E8 ? ? ? ? 84 C0 75 78 48 8B 0D ? ? ? ? E8 ? ? ? ? 3D DE C6 00 00";
        internal const string PressSitePattern =
            "48 8B 0D ? ? ? ? E8 ? ? ? ? 8B D7 48 8B C8 E8 ? ? ? ? 84 C0 0F 84 ? ? ? ? 40 38 B3 D3 04 00 00 0F 85 ? ? ? ? B9 15 00 00 00 E8 ? ? ? ? " +
            "84 C0 74 14 48 8B 05 ? ? ? ? 40 38 B0 CA 46 01 00 75 04 B0 01 EB 02 32 C0 40 38 B3 90 00 00 00 75 62 84 C0 0F 84";
        internal const string EndSitePattern =
            "4C 8B 83 A0 00 00 00 48 8B CB 8B 53 5C E8 ? ? ? ? 48 85 C0 74 14 8B 50 10 83 FA FF 74 0C 48 8B 0D ? ? ? ? E8 ? ? ? ? B2 01 48 8B CB E8 ? ? ? ? " +
            "40 38 B3 90 00 00 00 0F 85 ? ? ? ? 83 7B 58 05";
        // the game itself moves a timeline to its last frame (when a replay in the gallery is skipped)
        internal const string MoveSitePattern =
            "8D 41 FF 44 3B E0 7D 26 48 8B 53 38 48 39 B2 38 01 00 00 74 19 FF C9 C6 82 8D 01 00 00 01 0F 57 C0 F3 48 0F 2A C1 F3 0F 11 82 78 01 00 00";
        // a place in a timeline's own step: evaluate the frame when it is not the one of the last time, then go on if not paused
        internal const string TimelineSitePattern =
            "F3 0F 10 83 78 01 00 00 48 8B CB 0F 2E 83 7C 01 00 00 88 83 8A 01 00 00 74 15 B2 01 E8 ? ? ? ? 8B 83 78 01 00 00 89 83 7C 01 00 00 EB 07 " +
            "33 D2 E8 ? ? ? ? 33 FF 40 38 BB 88 01 00 00 0F 85";
        // a place in the game's clean-up after a cutscene: the "scene is prepared" flag
        internal const string LoadedSitePattern = "48 8B 05 ? ? ? ? C6 80 5C 9C 21 00 01 48 8B 05 ? ? ? ? C6 80 5D 9C 21 00 00";
        // a unit of a timeline: unit*(timeline, uint index)
        internal const string UnitPattern = "3B 91 6C 01 00 00 73 12 48 8B 81 48 01 00 00 8B D2 48 8B 04 D0 48 8B 40 08 C3";

        // Two places of the game's own skip that this mod does not use: the request to skip, and the test in the step that
        // decides whether the game's skip prompt runs. A mod that changes them ends cutscenes on the same button press.
        internal const string SkipRequestBytes = "80 B9 D3 04 00 00 00 74 33 80 B9 F0 04 00 00 00 75 2A";
        internal const string SkipTestBytes = "40 38 B3 D3 04 00 00 75 0D 40 38 B3 D1 04 00 00 0F 84 C7 02 00 00";
        internal const string OtherSkipMod = "another mod changes how cutscenes are skipped; remove it and restart the game";

        // ---- the staff rolls ----
        // the game's own request to leave a staff roll: void(player object). It sets the mark and stops all sounds.
        private const string RollSkipBytes = "80 B9 D0 04 00 00 00 75 2A 48 8B 41 38 F3 48 0F 2C 90 78 01 00 00 8B 41 6C 83 E8 3C 3B D0 7F 13 C6 81 D0 04 00 00 01 48 8B 0D ? ? ? ? E9 ? ? ? ? C3";
        // was one of the buttons pressed that open the game's skip prompt: bool()
        private const string PromptButtonBytes = "48 83 EC 28 48 8B 05 ? ? ? ? 80 B8 CA 46 01 00 00 74 07 32 C0 48 83 C4 28 C3 33 C9 E8 ? ? ? ? 84 C0 75 74 B9 01 00 00 00 E8 ? ? ? ? 84 C0 75 66";
        // in the step: the mark fades the picture out and then moves the scene to its last frame
        private const string RollStepBytes = "40 38 B3 F0 04 00 00 75 0D 40 38 B3 D0 04 00 00 0F 84 33 01 00 00 40 38 B3 F2 04 00 00";
        // after the scene both marks are cleared
        private const string RollClearBytes = "80 BB D1 04 00 00 00 75 09 80 BB D0 04 00 00 00 74 10 66 C7 83 D0 04 00 00 00 00 C6 83 F2 04 00 00 00";
        // the two endings: they go on to their last part, which waits for the end of the scene, once the movie plays (3)
        private const string RollEndingBytes = "48 8B 05 ? ? ? ? 83 78 64 03 75 20 48 8B 0D ? ? ? ? 45 33 C0 48 83 C1 38 0F 57 C9 E8 ? ? ? ? C7 87 A0 56 00 00 06 00 00 00";
        // the two windows with the credits: the mark puts them behind the dark picture (and stops the movie in the second one)
        private const string RollWindow1Bytes = "48 8B 05 ? ? ? ? 80 B8 D3 04 00 00 00 74 09 80 B8 F0 04 00 00 00 75 09 80 B8 D0 04 00 00 00 74 0D BA 61 00 00 00";
        private const string RollWindow2Bytes = "48 8B 05 ? ? ? ? 40 32 FF 40 38 B8 D3 04 00 00 74 09 40 38 B8 F0 04 00 00 75 09 80 B8 D0 04 00 00 00 74 10 BA 61 00 00 00";

        // ---- the cart of quest 301 ----
        // in the cart's update: it waits for the end of its motion, or starts motion 0x15 (motion, blend 10, start 0, speed 1, 0)
        private const string CartSiteBytes = "48 8B CB E8 ? ? ? ? 48 85 C0 0F 84 60 02 00 00 4C 8B 80 60 04 00 00 4D 85 C0 0F 84 50 02 00 00 8B 8B D4 0C 00 00 85 C9 74 43 " +
            "83 F9 01 0F 85 3D 02 00 00 49 8D 88 80 00 00 00 E8 ? ? ? ? 84 C0 0F 84 29 02 00 00 33 D2 44 89 B3 E4 0C 00 00 48 8B CB E8 ? ? ? ? 8B 83 C8 0C 00 00 " +
            "C7 83 C8 0C 00 00 02 00 00 00 E9 F6 01 00 00 48 8B 05 ? ? ? ? 83 78 58 04 0F 82 F2 01 00 00 49 8B 00 0F 57 DB 0F 29 B4 24 B0 00 00 00 BA 15 00 00 00 " +
            "F3 0F 10 35 ? ? ? ? 49 8B C8 0F 28 D6 4C 89 74 24 28 F3 44 0F 11 44 24 20 FF 50 78 41 8B FE 48 8D B3 20 0C 00 00";
        private const string CartModelBytes = "48 8B 81 98 0B 00 00 48 85 C0 74 06 F6 40 0C 0E 75 02 33 C0 C3";
        private const string MotionEndedBytes = "0F B6 41 0C C0 E8 02 24 01 C3";
        // starts a motion: void(motions of a model, uint motion, float blend, float start frame, float speed, ulong options)
        private const string MotionStartBytes = "48 83 EC 48 48 8B 44 24 78 44 8B C2 F3 0F 10 44 24 70 33 D2 4C 8B 09 48 89 44 24 30 F3 0F 11 44 24 28 F3 0F 11 5C 24 20 0F 28 DA 41 FF 91 80 00 00 00 48 83 C4 48 C3";
        // inside: the last frame is written to +0xE4, the frame to +0xDC
        private const string MotionFrameBytes = "F3 0F 11 B7 E4 00 00 00 F3 41 0F 5D F0 44 39 72 10 7D 08 48 83 8F 98 00 00 00 04 F3 0F 11 B7 DC 00 00 00";
        // how the game walks through all units of one kind
        private const string UnitWalkBytes = "48 69 DB F8 00 00 00 48 8B 9C 33 80 00 00 00 48 85 DB 74 44";
        private const string UnitNextBytes = "48 8B 5B 30 48 85 DB 75 BC";

        // small functions and places, compared to be sure of the offsets they use
        private const string QuestActiveBytes = "83 B9 F0 2F 01 00 FF 0F 95 C0 C3";
        private const string QuestIdBytes = "8B 41 4C C3";
        private const string UserDataBytes = "48 63 81 A0 00 00 00 48 69 C0 00 CC 26 00 48 03 81 A8 00 00 00 C3";
        private const string SeenBytes = "45 33 C0 48 8D 81 08 4D 10 00 66 0F 1F 44 00 00 39 10 74 13 41 FF C0 48 83 C0 04 41 81 F8 C8 00 00 00 72 EC 32 C0 C3";
        private const string StoryBytes = "40 53 48 83 EC 20 48 8B D9 E8 ? ? ? ? 8B 8B 24 24 10 00 84 C0";
        private const string ListEntryBytes = "3B 91 B0 00 00 00 72 03 33 C0 C3 8B C2 48 69 C0 98 00 00 00 48 03 81 A8 00 00 00 C3";
        private const string TriggerTypeBytes = "4C 8D 25 ? ? ? ? 4C 89 74 24 20 45 8B F0";
        private const string TriggerSizeBytes = "4C 89 26 41 B8 00 21 00 00 48 8D 8E 40 01 00 00";
        private const string SoundRequestBytes = "48 89 87 F0 00 00 00 4C 89 BF F8 00 00 00 48 89 BF 00 01 00 00 48 89 77 60 48 8B B4 24 90 00 00 00 48 89 5F 68 " +
            "4C 89 AC 24 80 00 00 00 4C 89 B4 24 88 00 00 00 0F B7 06 89 47 10 8B 46 04 89 47 14";

        // where they are in build 421810 (compared with what was found)
        internal const long StepRva = 0x1A85840, GateRva = 0x1A838C0, NumberRva = 0x1A83700, EndRva = 0x1A82BB0, FindRva = 0x1A83680, PressedRva = 0x18BCDC0;
        internal const long SkipSoundRva = 0x1B1EB50, StopEventRva = 0x230F0F0, HasEventRva = 0x22FEF50, TimelineSiteRva = 0x221EB77;
        internal const long LoadedSiteRva = 0x1A84742, UnitRva = 0x221E550, StoryRva = 0x1356800, ListEntryRva = 0x19DEA70;
        internal const long TriggerTypeSiteRva = 0x2153A49, TriggerSizeSiteRva = 0x2153A6F, SoundRequestSiteRva = 0x22FEFC7;
        internal const long QuestSiteOffset = 0x135, PressSiteOffset = 0x1B6, EndSiteOffset = 0x477, MoveSiteOffset = 0x7FA;
        internal const long SkipRequestRva = 0x1A83380, SkipTestOffset = 0x5D6;
        internal const long PlayerObjectRva = 0x500DE70;                     // the cutscene player
        internal const long AreaRva = 0x51C42B8, QuestRva = 0x500ED30, SaveRva = 0x5013950, SystemRva = 0x51C4640;
        internal const long SoundObjectRva = 0x500EA70, MusicObjectRva = 0x50139A0, TextureObjectRva = 0x5123A00;
        internal const long PadRva = 0x51C4558, KeyboardRva = 0x51C53B0;
        internal const long SoundTriggerTypeRva = 0x34D8358;                 // marks the units of a timeline that start sounds
        internal const long RollSkipRva = 0x1A8A170, PromptButtonRva = 0x1A83C60, RollStepOffset = 0x6FF, RollClearRva = 0x1A84BFF, StopAllRva = 0x1B1EBD0;
        internal const long RollEnding1Rva = 0x258291, RollEnding2Rva = 0x258701, RollWindow1Rva = 0xAD23E4, RollWindow2Rva = 0x1EBFE8A, MovieObjectRva = 0x51C4AF0;
        internal const long CartUpdateRva = 0x100CB80, CartSiteRva = 0x100CD12, CartModelRva = 0x1CEA920, MotionEndedRva = 0x23B8BE0, UnitsRva = 0x51238C8;
        internal const long MotionStartRva = 0x237B440, MotionStartInnerRva = 0x237B480, MotionFrameRva = 0x237B5CA, UnitWalkRva = 0x2563B1, UnitNextRva = 0x256400;
        internal const long CartTypeRva = 0x31FEC20, MotionTypeRva = 0x3519C78; // the function tables that mark the cart, and the motions of a model
        private const int UpdateSlot = 50, MotionStartSlot = 15, MotionStartInnerSlot = 16;

        internal long Exe, Step, Gate, Number, SkipSound, StopEvent, HasEvent, Pressed;
        internal readonly StringBuilder Report = new();

        // Is every byte at the address as in the pattern ("?" = any)?
        internal static bool Matches(long address, string pattern)
        {
            var parts = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var buf = new byte[parts.Length];
            if (!Mem.ReadBytes(address, buf, buf.Length)) return false;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i][0] != '?' && buf[i] != Convert.ToByte(parts[i], 16)) return false;
            return true;
        }

        internal static bool OtherSkipModFound(long exe) =>
            !Matches(exe + SkipRequestRva, SkipRequestBytes) || !Matches(exe + StepRva + SkipTestOffset, SkipTestBytes);

        // the address that a 32-bit relative operand at "at" points to (the operand ends the instruction)
        private static long Rel(long at) => Mem.Read(at, out int d) ? at + 4 + d : 0;

        internal static bool RightBuild(long exe) =>
            exe != 0 && Mem.Read(exe + 0x3C, out int pe) && pe > 0 && pe < 0x1000 && Mem.Read(exe + pe + 8, out uint stamp) && stamp == Stamp421810;

        // Finds and checks everything. Returns null when all is as expected, otherwise the first difference.
        // scan: all addresses in the exe that match a pattern.
        internal string Locate(long exe, Func<string, IReadOnlyList<long>> scan)
        {
            Exe = exe;
            if (exe == 0) return "the game's exe was not found";
            if (!Mem.Read(exe + 0x3C, out int pe) || pe <= 0 || pe >= 0x1000 || !Mem.Read(exe + pe + 8, out uint stamp)) return "the exe header could not be read";
            if (stamp != Stamp421810) return $"this game version is not supported (time stamp 0x{stamp:X8}, build 421810 has 0x{Stamp421810:X8})";
            if (OtherSkipModFound(exe)) return OtherSkipMod;

            string problem = null;
            long One(string name, string pattern, long expected)
            {
                if (problem != null) return 0;
                var hits = scan(pattern);
                int n = hits?.Count ?? 0;
                if (n != 1) { problem = $"{name}: {n} matches{(n == 0 ? " (changed by another mod, or this mod was loaded a second time: restart the game)" : "")}"; return 0; }
                Report.Append($" {name}=+0x{hits[0] - exe:X}");
                if (hits[0] != exe + expected) problem = $"{name}: found at +0x{hits[0] - exe:X}, expected +0x{expected:X}";
                return hits[0];
            }
            void Same(string name, long found, long expected)
            {
                if (problem == null && found != exe + expected) problem = $"{name}: +0x{found - exe:X}, expected +0x{expected:X}";
            }
            void Bytes(string name, long at, string pattern)
            {
                if (problem == null && !Matches(at, pattern)) problem = $"{name}: other bytes";
            }

            Step = One("step", StepPattern, StepRva);
            Gate = One("own skip check", GatePattern, GateRva);
            Number = One("scene number", NumberPattern, NumberRva);
            One("find", FindPattern, FindRva);
            SkipSound = One("skip sound", SkipSoundPattern, SkipSoundRva);
            StopEvent = One("stop event", StopEventPattern, StopEventRva);
            HasEvent = One("has event", HasEventPattern, HasEventRva);
            One("timeline site", TimelineSitePattern, TimelineSiteRva);
            One("timeline unit", UnitPattern, UnitRva);
            long quest = One("quest site", QuestSitePattern, StepRva + QuestSiteOffset);
            long press = One("press site", PressSitePattern, StepRva + PressSiteOffset);
            long end = One("end site", EndSitePattern, StepRva + EndSiteOffset);
            One("move site", MoveSitePattern, StepRva + MoveSiteOffset);
            long loaded = One("loaded site", LoadedSitePattern, LoadedSiteRva);
            if (problem != null) return problem;

            // the game's own skip calls exactly these functions with these objects
            Same("lookup call", Rel(end + 0x0E), FindRva);
            Same("sound object", Rel(end + 0x22), SoundObjectRva);
            Same("sound call", Rel(end + 0x27), SkipSoundRva);
            Same("end call", Rel(end + 0x31), EndRva);
            Same("save object", Rel(press + 3), SaveRva);
            Bytes("save slot function", Rel(press + 8), UserDataBytes);
            Bytes("seen list function", Rel(press + 0x12), SeenBytes);
            Pressed = Rel(press + 0x31);
            Same("button call", Pressed, PressedRva);
            Bytes("button function", Pressed, PressedPattern);
            Same("system object", Rel(press + 0x3C), SystemRva);
            Same("quest object", Rel(quest + 3), QuestRva);
            Bytes("quest active function", Rel(quest + 8), QuestActiveBytes);
            Same("quest object (2)", Rel(quest + 0x13), QuestRva);
            Bytes("quest id function", Rel(quest + 0x18), QuestIdBytes);
            Same("area object", Rel(Step + 0x2E), AreaRva);
            Same("pad object", Rel(Pressed + 0x0D), PadRva);
            Same("keyboard object", Rel(Pressed + 0x20), KeyboardRva);
            // the other functions work on the same objects and lists
            Same("own skip check: quest object", Rel(Gate + 0x0C), QuestRva);
            Same("own skip check: lookup call", Rel(Gate + 0x2A), FindRva);
            Same("scene number: lookup call", Rel(Number + 0x23), FindRva);
            Same("skip sound: sound object", Rel(SkipSound + 0x2B), SoundObjectRva);
            Same("skip sound: music object", Rel(SkipSound + 0x5A), MusicObjectRva);
            Same("texture object", Rel(loaded + 3), TextureObjectRva);
            Bytes("scene list function", exe + ListEntryRva, ListEntryBytes);
            Bytes("story progress function", exe + StoryRva, StoryBytes);
            Bytes("sound trigger type site", exe + TriggerTypeSiteRva, TriggerTypeBytes);
            Same("sound trigger type", Rel(exe + TriggerTypeSiteRva + 3), SoundTriggerTypeRva);
            Bytes("sound trigger size site", exe + TriggerSizeSiteRva, TriggerSizeBytes);
            Bytes("sound request site", exe + SoundRequestSiteRva, SoundRequestBytes);
            return problem;
        }

        // The two special ways. A difference here only means that these scenes are left alone; everything else works.
        // Each gives null when all is as expected.
        internal static string CheckRolls(long exe)
        {
            string problem = null;
            void Bytes(string name, long rva, string pattern) { if (problem == null && !Matches(exe + rva, pattern)) problem = name + ": other bytes"; }
            void Same(string name, long found, long rva) { if (problem == null && found != exe + rva) problem = $"{name}: +0x{found - exe:X}, expected +0x{rva:X}"; }
            Bytes("skip request", RollSkipRva, RollSkipBytes);
            Same("sound object", Rel(exe + RollSkipRva + 0x2A), SoundObjectRva);
            Same("sound call", Rel(exe + RollSkipRva + 0x2F), StopAllRva);
            Bytes("prompt buttons", PromptButtonRva, PromptButtonBytes);
            Same("prompt button call", Rel(exe + PromptButtonRva + 0x1E), PressedRva);
            Bytes("step", StepRva + RollStepOffset, RollStepBytes);
            Bytes("clean-up", RollClearRva, RollClearBytes);
            foreach (long rva in new[] { RollEnding1Rva, RollEnding2Rva })
            {
                Bytes("ending", rva, RollEndingBytes);
                Same("movie object", Rel(exe + rva + 3), MovieObjectRva);
            }
            Bytes("credits window", RollWindow1Rva, RollWindow1Bytes);
            Same("credits window: player object", Rel(exe + RollWindow1Rva + 3), PlayerObjectRva);
            Bytes("credits window (2)", RollWindow2Rva, RollWindow2Bytes);
            Same("credits window (2): player object", Rel(exe + RollWindow2Rva + 3), PlayerObjectRva);
            return problem;
        }

        internal static string CheckCart(long exe)
        {
            string problem = null;
            void Bytes(string name, long rva, string pattern) { if (problem == null && !Matches(exe + rva, pattern)) problem = name + ": other bytes"; }
            void Same(string name, long found, long rva) { if (problem == null && found != exe + rva) problem = $"{name}: +0x{found - exe:X}, expected +0x{rva:X}"; }
            void Slot(string name, long table, int slot, long rva) { if (problem == null && (!Mem.Read(exe + table + slot * 8L, out long f) || f != exe + rva)) problem = name + ": another function in the table"; }
            Bytes("cart", CartSiteRva, CartSiteBytes);
            Same("cart: model call", Rel(exe + CartSiteRva + 4), CartModelRva);
            Same("cart: motion end call", Rel(exe + CartSiteRva + 0x3C), MotionEndedRva);
            Same("cart: player object", Rel(exe + CartSiteRva + 0x71), PlayerObjectRva);
            Bytes("model of the cart", CartModelRva, CartModelBytes);
            Bytes("motion end", MotionEndedRva, MotionEndedBytes);
            Bytes("motion start", MotionStartRva, MotionStartBytes);
            Bytes("motion frame", MotionFrameRva, MotionFrameBytes);
            Bytes("units", UnitWalkRva, UnitWalkBytes);
            Bytes("next unit", UnitNextRva, UnitNextBytes);
            Slot("cart", CartTypeRva, UpdateSlot, CartUpdateRva);
            Slot("motions", MotionTypeRva, MotionStartSlot, MotionStartRva);
            Slot("motions (2)", MotionTypeRva, MotionStartInnerSlot, MotionStartInnerRva);
            return problem;
        }
    }

    // ---------- own log file ----------
    // <plugin folder>\logs\SkipCutscenes_<date>_<time>.log, "HH:mm:ss.fff [frame] text", at most MaxLines lines per file.
    internal sealed class LogFile
    {
        private const int MaxLines = 20000;
        private readonly object _lock = new();
        private StreamWriter _w;
        private int _lines;
        private volatile bool _open;
        internal long Frame;                 // counted in OnUpdate
        internal bool IsOpen => _open;

        // null = opened (or already open), otherwise why not
        internal string Open(string dir)
        {
            lock (_lock)
            {
                if (_w != null) return null;
                try
                {
                    Directory.CreateDirectory(dir);
                    var fs = new FileStream(Path.Combine(dir, $"SkipCutscenes_{DateTime.Now:yyyy-MM-dd_HHmmss}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _w = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
                    _lines = 0;
                    _open = true;
                    return null;
                }
                catch (Exception e) { _w = null; _open = false; return e.Message; }
            }
        }

        internal void Write(string text)
        {
            if (!_open) return;
            lock (_lock)
            {
                try
                {
                    if (_w == null || _lines > MaxLines) return;
                    _w.WriteLine(++_lines > MaxLines ? "no more lines are written to this file" : $"{DateTime.Now:HH:mm:ss.fff} [{Volatile.Read(ref Frame)}] {text}");
                }
                catch { }
            }
        }

        internal void Close()
        {
            lock (_lock)
            {
                _open = false;
                try { _w?.Dispose(); } catch { }
                _w = null;
            }
        }
    }
}
