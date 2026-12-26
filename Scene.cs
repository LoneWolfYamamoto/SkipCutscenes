// SkipCutscenes: what the game knows about a cutscene (its list of scenes, its timeline and the sounds of it).
using System;
using System.Collections.Generic;
using System.Threading;

namespace SkipCutscenes
{
    // ---------- the game's list of scenes ----------
    // Every quest and every hub story step loads its own list. An entry has a number of its own, which is not the number of
    // the cutscene.
    internal struct SceneEntry
    {
        internal const int Size = 0x98;
        internal long Address;
        internal int EntryId;              // its number in the list
        internal int Type;                 // 0 = an ordinary cutscene
        internal int DemoId;               // the cutscene number
        internal long Timeline;
        internal int Kind, KindValue;      // started by: 1 = quest (id), 3 = hub story step, 4 = end of a quest (id)
        internal int Linked;
        internal byte Fade;                // the game brightens the screen again after this scene
        internal int Flag;
        internal byte Option0, PlayAgain, Option2, Option3;
    }

    internal static class SceneList
    {
        private const int Entries = 0xA8, Count = 0xB0, MaxEntries = 1000;

        internal static int Length(long list) => list != 0 && Mem.Read(list + Count, out uint n) && n <= MaxEntries ? (int)n : 0;

        internal static bool Read(long list, int index, byte[] buf, out SceneEntry e)
        {
            e = default;
            long first = Mem.Ptr(list + Entries);
            if (first == 0 || !Mem.ReadBytes(first + (long)index * SceneEntry.Size, buf, SceneEntry.Size)) return false;
            e.Address = first + (long)index * SceneEntry.Size;
            e.EntryId = BitConverter.ToInt32(buf, 0x08);
            e.Type = BitConverter.ToInt32(buf, 0x0C);
            e.DemoId = BitConverter.ToInt32(buf, 0x10);
            e.Timeline = BitConverter.ToInt64(buf, 0x18);
            e.Kind = BitConverter.ToInt32(buf, 0x30);
            e.KindValue = BitConverter.ToInt32(buf, 0x34);
            e.Linked = BitConverter.ToInt32(buf, 0x38);
            e.Fade = buf[0x3C];
            e.Flag = BitConverter.ToInt32(buf, 0x48);
            e.Option0 = buf[0x50]; e.PlayAgain = buf[0x51]; e.Option2 = buf[0x52]; e.Option3 = buf[0x53];
            return true;
        }

        // The entry with this number, the first one as in the game.
        internal static bool Find(long list, int entryId, byte[] buf, out SceneEntry e)
        {
            e = default;
            if (list == 0 || entryId == -1) return false;
            int n = Length(list);
            for (int i = 0; i < n; i++)
            {
                if (!Read(list, i, buf, out e)) return false;
                if (e.EntryId == entryId) return true;
            }
            e = default;
            return false;
        }
    }

    // ---------- the play position of a timeline ----------
    // A scene is one timeline: the frame that is played (60 = 1 second), and tracks with keys. On every frame the game sets each
    // track to its last key up to that frame, so after a jump everything stands as if the scene had been watched up to there.
    // The game skips its own small scenes in the same way, at the same place in its frame: it writes the frame number.
    internal static class Timeline
    {
        private const int Alive = 0xC, Data = 0x138, Frame = 0x178, Paused = 0x188;
        private const int TrackArray = 0x140, TrackCount = 0x168, TrackSize = 0x78, TrackType = 0x68, WholeNumber = 6;
        private const int MaxTracks = 16384, MaxKeys = 4096;

        // false = there is no timeline that plays. The game pauses it when it ends the scene; the frame is still told then.
        internal static bool Playing(long timeline, out float frame)
        {
            frame = 0;
            return timeline != 0 && Mem.Read(timeline + Alive, out byte life) && (life & 0xE) != 0 && Mem.Ptr(timeline + Data) != 0 &&
                   Mem.Read(timeline + Frame, out frame) && Mem.Read(timeline + Paused, out byte paused) && paused == 0;
        }

        // Forward only. The game evaluates the new frame at the start of its next frame.
        internal static bool MoveTo(long timeline, float to) => Playing(timeline, out float now) && now < to && Mem.WriteFloat(timeline + Frame, to);

        // Where a move from one frame to another has to stop on the way. For nearly everything the last key counts, so there is
        // no stop in most scenes. But a monster of the map gets its looks from a number, and each number changes only some of its
        // parts: when several of them follow each other, all but the last are stops, or the monster would keep the looks of the
        // middle of the scene for the hunt.
        internal static IEnumerable<float> Stops(long timeline, float from, float to)
        {
            var stops = new SortedSet<float>();
            long tracks = Mem.Ptr(timeline + TrackArray);
            if (tracks == 0 || !Mem.Read(timeline + TrackCount, out uint count) || count > MaxTracks) return stops;
            var track = new byte[TrackSize];
            for (uint i = 0; i < count; i++)
            {
                if (!Mem.ReadBytes(tracks + (long)i * TrackSize, track, TrackSize) || BitConverter.ToUInt32(track, TrackType) != WholeNumber) continue;
                long head = BitConverter.ToInt64(track, 0);
                if (!Mem.Read(head + 2, out ushort keys) || keys < 2 || keys > MaxKeys || !Mem.Read(head + 8, out long name) || !Mem.Read(head + 0x20, out long at)) continue;
                if (!Mem.IsText(name, "mConditionNo")) continue;
                float last = 0;
                for (int n = 0; n < keys && Mem.Read(at + n * 4L, out uint key); n++)
                {
                    float frame = key & 0xFFFFFF;
                    if (frame <= from) continue;
                    if (frame > to) break;
                    if (last > 0) stops.Add(last);
                    last = frame;
                }
            }
            return stops;
        }
    }

    // ---------- the staff rolls ----------
    // See SkipRules.StaffRolls. Two bytes of the cutscene player: the mark "leave this scene", and one that must be set too for the
    // step to look at the mark. The second one also makes the step open the game's own "hold to skip" prompt on a button press;
    // so it is taken away for a step in which such a button was pressed.
    internal static class StaffRoll
    {
        internal const int Leave = 0x4D0, Allowed = 0x4D1;
        private const int MovieState = 0x64, MoviePlaying = 3;

        internal static bool MoviePlays(long exe)
        {
            long movie = Mem.Ptr(exe + GameCode.MovieObjectRva);
            return movie != 0 && Mem.Read(movie + MovieState, out int state) && state == MoviePlaying;
        }
    }

    // ---------- the cart of quest 301 ----------
    // See SkipRules.CartScene. The cart is a unit of the map with a model of its own and three animals or people that pull it. All
    // four play a motion of 2012 frames that does not move the unit itself, so another start frame changes no position on the map.
    // Called on the game's main thread, after the game has updated its units for this frame.
    internal static unsafe class Cart
    {
        private const int LineSize = 0xF8, LineFirst = 0x80, LineCount = 0x3E38, MaxLines = 64, MaxUnits = 20000, Next = 0x30, Alive = 0xC;
        private const int State = 0xCC8, Part = 0xCD4, Model = 0xB98, Helpers = 0xC20, HelperSize = 0x18, HelperCount = 3;
        private const int Motions = 0x460, Owner = 0x60, MotionNumber = 0x8A, MotionState = 0x8C, Frame = 0xDC, LastFrame = 0xE4, Speed = 0xEC;
        private const int CartMotion = 0x15, HelperMotion = 0x111, Length = 2011;
        private const float Blend = 0f;                        // no blending: the cart would be seen sliding to its new place

        internal static bool IsAlive(long unit) => unit != 0 && Mem.Read(unit + Alive, out byte life) && (life & 0xE) != 0;

        private static bool IsCart(long exe, long unit) => IsAlive(unit) && Mem.Read(unit, out long type) && type == exe + GameCode.CartTypeRva;

        // Looks through the game's lists of units. 0 = not there.
        internal static long Find(long exe)
        {
            long units = Mem.Ptr(exe + GameCode.UnitsRva);
            if (units == 0 || !Mem.Read(units + LineCount, out uint lines)) return 0;
            int left = MaxUnits;
            for (uint i = 0; i < Math.Min(lines, MaxLines); i++)
                for (long u = Mem.Ptr(units + i * LineSize + LineFirst); u != 0 && left-- > 0; u = Mem.Ptr(u + Next))
                    if (IsCart(exe, u)) return u;
            return 0;
        }

        // the motions of a unit, when it plays exactly this one and has not reached its end; otherwise 0
        private static long Playing(long exe, long unit, int motion, out float frame)
        {
            frame = 0;
            if (!IsAlive(unit)) return 0;
            long m = Mem.Ptr(unit + Motions);
            return m != 0 && Mem.Read(m, out long type) && type == exe + GameCode.MotionTypeRva && Mem.Ptr(m + Owner) == unit &&
                   Mem.Read(m + MotionNumber, out ushort number) && number == motion && Mem.Read(m + MotionState, out ushort state) && (state & 4) == 0 &&
                   Mem.Read(m + LastFrame, out float last) && last == Length && Mem.Read(m + Speed, out float speed) && speed == 1f &&
                   Mem.Read(m + Frame, out frame) && frame >= 0 && frame < last ? m : 0;
        }

        // Can the scene be moved? Yes when the cart plays the motion it waits for (state 1, part 1), or does not wait any more (2, 3).
        internal static bool Ready(long exe, ref long cart)
        {
            if (!IsCart(exe, cart)) cart = Find(exe);
            if (cart == 0 || !Mem.Read(cart + State, out int state)) return false;
            return state is 2 or 3 || state == 1 && Mem.Read(cart + Part, out int part) && part == 1 && Playing(exe, Mem.Ptr(cart + Model), CartMotion, out _) != 0;
        }

        // Starts the motions again at a later frame, as far ahead as the scene was moved. Returns what was done, for the log.
        internal static string Move(long exe, long cart, float ahead, delegate* unmanaged<nint, uint, float, float, float, ulong, void> start)
        {
            string done = "";
            void One(long unit, int motion)
            {
                long m = Playing(exe, unit, motion, out float frame);
                if (m == 0) { done += $" 0x{motion:X}: not playing"; return; }
                float to = Math.Min(frame + ahead, Length - 1);
                start((nint)m, (uint)motion, Blend, to, 1f, 0);
                done += $" 0x{motion:X}: {frame:0.0} -> {to:0.0}";
            }
            One(Mem.Ptr(cart + Model), CartMotion);
            for (int i = 0; i < HelperCount; i++) One(Mem.Ptr(cart + Helpers + i * HelperSize), HelperMotion + i);
            return done;
        }

        // state / part of the cart, for the log
        internal static string Tell(long exe, long cart) =>
            IsCart(exe, cart) && Mem.Read(cart + State, out int state) && Mem.Read(cart + 0xCD0, out int step) && Mem.Read(cart + Part, out int part) ? $"{state}/{step}/{part}" : "gone";
    }

    // ---------- the sounds of a timeline ----------
    // The units of a timeline that start sounds keep a list of what is still playing, four lists each. A sound does not end
    // with its scene, so the ids of the sounds that still play are copied here, to be stopped: voices, effects and the scene's
    // own music (see SkipRules.MusicNumber). Other music and the sounds of the map are left alone. Each list is read under its
    // own lock. The lock is released before anything is stopped, because the game takes its sound lock first and the lock of a
    // list second.
    internal static class TimelineSound
    {
        private const int UnitCount = 0x16C, UnitArray = 0x148, UnitPointer = 0x8;
        private const int Lists = 0x140 + 8, ListSize = 0x840, ListsPerUnit = 4;
        private const int Playing = 0xD0, PlayingArray = 0xE0, Lock = 0xE8, SoundNumber = 0x10, SoundId = 0x14, SoundBank = 0x60, BankName = 0xC;
        private const int MaxUnits = 8192, MaxPlaying = 256, MaxSounds = 512;

        internal struct Result { internal int Units, OwnMusic, MusicLeft, NotReadable; }

        // ownMusic: the number of the music that is stopped too, 0 = none
        internal static Result Collect(long timeline, long triggerType, int ownMusic, List<uint> ids)
        {
            var r = new Result();
            ids.Clear();
            if (timeline == 0 || !Mem.Read(timeline + UnitCount, out uint count) || count > MaxUnits) { r.NotReadable++; return r; }
            long array = Mem.Ptr(timeline + UnitArray);
            if (array == 0) { if (count != 0) r.NotReadable++; return r; }
            for (uint i = 0; i < count; i++)
            {
                long slot = Mem.Ptr(array + i * 8L);
                long unit = slot == 0 ? 0 : Mem.Ptr(slot + UnitPointer);
                if (unit == 0 || !Mem.Read(unit, out long type) || type != triggerType) continue;
                r.Units++;
                for (int k = 0; k < ListsPerUnit; k++)
                    if (!CopyList(unit + Lists + (long)k * ListSize, ownMusic, ids, ref r)) r.NotReadable++;
            }
            return r;
        }

        // Is this the name of a file with music ("common\sound\bgm_cmn"), or with the sounds of a map ("sound\env\...")? The voices
        // and effects of the scenes are in "sound\event\...".
        internal static bool IsMusic(string bank) => bank.Contains("bgm", StringComparison.OrdinalIgnoreCase);
        internal static bool IsMap(string bank) => bank.Contains("\\env\\", StringComparison.OrdinalIgnoreCase);

        private static bool CopyList(long list, int ownMusic, List<uint> ids, ref Result r)
        {
            if (!Mem.Read(list + Lock + 0x20, out long _)) return false;
            if (!Enter(list + Lock)) return false;
            try
            {
                if (!Mem.Read(list + Playing, out uint n) || n > MaxPlaying) return false;
                if (n == 0) return true;
                long array = Mem.Ptr(list + PlayingArray);
                if (array == 0) return false;
                for (uint i = 0; i < n; i++)
                {
                    long sound = Mem.Ptr(array + i * 8L);
                    if (sound == 0 || !Mem.Read(sound + SoundId, out uint id)) continue;
                    long bank = Mem.Ptr(sound + SoundBank);
                    string name = bank == 0 ? "" : Mem.Text(bank + BankName);
                    if (IsMap(name)) { r.MusicLeft++; continue; }
                    if (IsMusic(name))
                    {
                        if (ownMusic <= 0 || !Mem.Read(sound + SoundNumber, out int number) || number != ownMusic) { r.MusicLeft++; continue; }
                        r.OwnMusic++;
                    }
                    if (ids.Count < MaxSounds) ids.Add(id);        // the same id twice = two sounds
                }
                return true;
            }
            finally { Mem.LeaveCriticalSection((nint)(list + Lock)); }
        }

        // The game holds these locks for a moment only. This one gives up after about 50 ms instead of waiting for ever.
        private static bool Enter(long section)
        {
            for (int i = 0; i < 100; i++)
            {
                if (Mem.TryEnterCriticalSection((nint)section)) return true;
                if (i < 50) Thread.Yield(); else Thread.Sleep(1);
            }
            return false;
        }
    }
}
