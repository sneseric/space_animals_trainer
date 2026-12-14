// Trainer for the SpaceAnimalsRecomp PC build (dark mode). Rebuild with "build.bat" after editing.
// Works on the running game's memory only. It never changes game files.
//
// Infinite health: hits, hit effects and collisions stay on; the trainer puts the
// ship's health back to full right after it drops.
// Hyper laser, lives and bombs: the trainer holds a whole number at a set value.
// Hits: shows the player's hit count; type a number and press Enter to set it.
// Slow motion: holds the engine's "sim.speed_factor" setting at 0.5 (whole game at half speed).
// TO ADD A CHEAT LIKE THESE: add one line to the "holds" list in TrainerForm.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public static class GameMem {
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr written);

    public static IntPtr Open(int pid) { return OpenProcess(0x0400 | 0x0010 | 0x0020 | 0x0008, false, pid); }
    public static void Close(IntPtr h) { CloseHandle(h); }

    public static byte[] Read(IntPtr h, ulong addr, int size) {
        byte[] b = new byte[size]; IntPtr n;
        if (!ReadProcessMemory(h, (IntPtr)(long)addr, b, (IntPtr)size, out n) || n.ToInt64() != size) return null;
        return b;
    }

    public static bool Write(IntPtr h, ulong addr, byte[] data) {
        IntPtr n;
        return WriteProcessMemory(h, (IntPtr)(long)addr, data, (IntPtr)data.Length, out n);
    }
}

// The game keeps a table of its live script objects. The ship is found there by
// type name, so no address is saved and restarts are handled.
public static class Ship {
    const ulong TableGlobal = 0x7104000000UL + 0xf0ac058;
    const int Record = 0x58, Block = 1000, MaxRecords = 40000;
    static readonly string[] Names = { "bluemarine_state.vscript", "arwing_state.vscript", "landmaster_state.vscript" };

    static ulong Pointer(IntPtr h, ulong a) { byte[] b = GameMem.Read(h, a, 8); return b == null ? 0 : BitConverter.ToUInt64(b, 0); }
    static bool InGame(ulong p) { return p >= 0x7000000000UL && p < 0x8000000000UL; }

    static string TypeName(IntPtr h, ulong type) {
        ulong p = Pointer(h, type + 0x18);
        if (!InGame(p)) return null;
        byte[] b = GameMem.Read(h, p, 32);
        if (b == null) return null;
        int n = Array.IndexOf(b, (byte)0);
        return n < 1 ? null : Encoding.ASCII.GetString(b, 0, n);
    }

    public static bool IsShip(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        return InGame(type) && Array.IndexOf(Names, TypeName(h, type)) >= 0;
    }

    // The campaign object (holds lives) keeps its name inside the type record.
    public static bool IsCampaign(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        if (!InGame(type)) return false;
        byte[] b = GameMem.Read(h, type + 0x14, 17);
        return b != null && Encoding.ASCII.GetString(b) == "campaign.vscript\0";
    }

    // Key: object. Value: the table slot that lists it.
    public static Dictionary<ulong, ulong> Find(IntPtr h) { return FindObjects(h, IsShip); }
    public static Dictionary<ulong, ulong> FindCampaign(IntPtr h) { return FindObjects(h, IsCampaign); }
    public static Dictionary<ulong, ulong> FindBomb(IntPtr h) { return FindObjects(h, IsBomb); }

    // The Fichina fight controller: holds the level's event clock and the on-screen bomb countdown.
    public static bool IsBomb(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        return InGame(type) && TypeName(h, type) == "wolf_controller_fo.vscript";
    }

    static Dictionary<ulong, ulong> FindObjects(IntPtr h, Func<IntPtr, ulong, bool> match, int maxRecords = MaxRecords) {
        Dictionary<ulong, ulong> found = new Dictionary<ulong, ulong>();
        ulong global = Pointer(h, TableGlobal);
        if (!InGame(global)) return found;
        ulong table = Pointer(h, global + 0xd8);
        if (!InGame(table)) return found;
        Dictionary<ulong, bool> types = new Dictionary<ulong, bool>();
        for (int first = 0; first < maxRecords; first += Block) {
            byte[] block = GameMem.Read(h, table + (ulong)(first * Record), Block * Record);
            if (block == null) break;
            for (int i = 0; i < Block; i++) {
                ulong obj = BitConverter.ToUInt64(block, i * Record);
                if (!InGame(obj)) continue;
                ulong type = Pointer(h, obj);
                if (!InGame(type)) continue;
                bool ship;
                if (!types.TryGetValue(type, out ship)) types[type] = ship = match(h, obj);
                if (ship) found[obj] = table + (ulong)((first + i) * Record);
            }
        }
        return found;
    }

    // Reads max (+0xA8) and health (+0xAC). A dead ship (0) is left alone.
    public static bool Refill(IntPtr h, ulong obj, ulong slot, bool write, out float health, out float max, out bool restored) {
        health = max = 0; restored = false;
        // A restart frees the old ship and reuses its memory: never touch an unlisted one.
        if (Pointer(h, slot) != obj || !IsShip(h, obj)) return false;
        byte[] b = GameMem.Read(h, obj + 0xA8, 8);
        if (b == null) return false;
        max = BitConverter.ToSingle(b, 0); health = BitConverter.ToSingle(b, 4);
        if (!(max >= 50 && max <= 2000 && health >= 0 && health <= max)) return false;
        if (write && health > 0 && health < max) restored = GameMem.Write(h, obj + 0xAC, BitConverter.GetBytes(max));
        return true;
    }

    // Keeps a whole number at "target". Writes only to a listed object of the right
    // kind, and only if the current number is in the expected range.
    public static bool HoldValue(IntPtr h, ulong obj, ulong slot, Hold cheat, bool write, out int now) {
        now = 0;
        if (Pointer(h, slot) != obj) return false;
        if (cheat.OnCampaign ? !IsCampaign(h, obj) : !IsShip(h, obj)) return false;
        if (!cheat.OnCampaign) {   // leave a dead or unready ship alone
            float hp, max; bool restored;
            if (!Refill(h, obj, slot, false, out hp, out max, out restored) || hp <= 0) return false;
        }
        if (cheat.Gauge) {
            byte[] g = GameMem.Read(h, obj + 0x98, 12);   // +0x98 gauge size, +0xA0 amount used
            if (g == null) return false;
            float size = BitConverter.ToSingle(g, 0), used = BitConverter.ToSingle(g, 8);
            if (!(size >= 1 && size <= 1000 && used >= 0 && used <= size + 1)) return false;
            // Never write 0: the game must finish the recharge itself, or the boost stays locked.
            if (write && used > size / 2 && GameMem.Write(h, obj + 0xA0, BitConverter.GetBytes(1f))) used = 1;
            now = (int)Math.Round(100 * Math.Max(0, size - used) / size);   // percent of the bar left
            return true;
        }
        byte[] b = GameMem.Read(h, obj + cheat.Offset, 4);
        if (b == null) return false;
        now = BitConverter.ToInt32(b, 0);
        if (now < 0 || now > cheat.Highest) return false;
        if (write && now != cheat.Target && GameMem.Write(h, obj + cheat.Offset, BitConverter.GetBytes(cheat.Target))) now = cheat.Target;
        return true;
    }

    // Hit counter (the on-screen "hits" number): the int at +0x6c of the player's ship. Teammates are
    // arwing_state too but have no boost gauge (+0x98 size 0), so they are skipped. Found 2026-12-02
    // on Corneria (69 -> 74 after five hits). set < 0 only reads; set >= 0 writes that number once.
    public static bool Hits(IntPtr h, ulong obj, ulong slot, int set, out int hits) {
        hits = 0;
        if (Pointer(h, slot) != obj || !IsShip(h, obj)) return false;
        byte[] g = GameMem.Read(h, obj + 0x98, 4);
        if (g == null || !(BitConverter.ToSingle(g, 0) >= 1)) return false;
        byte[] b = GameMem.Read(h, obj + 0x6c, 4);
        if (b == null) return false;
        hits = BitConverter.ToInt32(b, 0);
        if (hits < 0 || hits > 99999) return false;
        if (set >= 0 && set != hits && GameMem.Write(h, obj + 0x6c, BitConverter.GetBytes(set))) hits = set;
        return true;
    }

    // A teammate is an arwing_state with no boost gauge (+0x98 size is 0; the player's is not).
    // Its health is kept full: damage from the player, mines or enemies is healed back.
    public static bool KeepWingman(IntPtr h, ulong obj, ulong slot, bool write, out bool isWingman) {
        isWingman = false;
        if (Pointer(h, slot) != obj) return false;
        ulong type = Pointer(h, obj);
        if (!InGame(type) || TypeName(h, type) != "arwing_state.vscript") return false;
        byte[] g = GameMem.Read(h, obj + 0x98, 4);
        if (g == null || BitConverter.ToSingle(g, 0) != 0f) return false;
        byte[] b = GameMem.Read(h, obj + 0xA8, 8);
        if (b == null) return false;
        float max = BitConverter.ToSingle(b, 0), hp = BitConverter.ToSingle(b, 4);
        if (!(max >= 50 && max <= 2000 && hp >= 0 && hp <= max)) return false;
        isWingman = true;
        // A dead one (0) is left alone; a hit that drains it is healed within one tick.
        if (write && hp > 0 && hp < max) GameMem.Write(h, obj + 0xAC, BitConverter.GetBytes(max));
        return true;
    }

    // wingmen_manager +0x38/+0x3c/+0x40: HP of the three teammates (255 full; hits subtract; -1 = out of the game).
    // Only a value in 1..254 is restored, so scripted exits (-1/0) still happen.
    static bool IsManager(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        return InGame(type) && TypeName(h, type) == "wingmen_manager.vscript";
    }
    public static Dictionary<ulong, ulong> FindManagers(IntPtr h) { return FindObjects(h, IsManager); }
    public static bool KeepManager(IntPtr h, ulong obj, ulong slot, bool write) {
        if (Pointer(h, slot) != obj || !IsManager(h, obj)) return false;
        byte[] b = GameMem.Read(h, obj + 0x38, 12);
        if (b == null) return false;
        for (int i = 0; i < 3; i++) {
            int v = BitConverter.ToInt32(b, i * 4);
            if (write && v > 0 && v < 255) GameMem.Write(h, obj + 0x38 + (ulong)(i * 4), BitConverter.GetBytes(255));
        }
        return true;
    }

    static bool IsWingObj(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        if (!InGame(type)) return false;
        string n = TypeName(h, type);
        return n == "trigger_wing_status.vscript" || n == "arwing_broken_wing_effect.vscript" || n == "arwing_controller.vscript" || n == "arwing_state.vscript";
    }
    public static Dictionary<ulong, ulong> FindWings(IntPtr h) { return FindObjects(h, IsWingObj); }

    // Broken-wing state seen in the game's wing objects (healthy values on the right):
    //   trigger_wing_status:       +0x94 1->0, +0x110 byte0 1->0, +0x12c 0->1
    //   arwing_broken_wing_effect: +0x98 1->0, +0x9c byte1 1->0, +0xc0 byte0 1->0
    public static bool KeepWings(IntPtr h, ulong obj, ulong slot, bool write, out bool broken) {
        broken = false;
        if (Pointer(h, slot) != obj) return false;
        ulong type = Pointer(h, obj);
        if (!InGame(type)) return false;
        string n = TypeName(h, type);
        if (n == "trigger_wing_status.vscript") {
            byte[] f = GameMem.Read(h, obj + 0x94, 4), g = GameMem.Read(h, obj + 0x110, 1), k = GameMem.Read(h, obj + 0x12c, 4);
            if (f == null || g == null || k == null) return false;
            broken = BitConverter.ToInt32(f, 0) == 1 || g[0] == 1;
            if (write && BitConverter.ToInt32(f, 0) == 1) GameMem.Write(h, obj + 0x94, BitConverter.GetBytes(0));
            if (write && g[0] == 1) GameMem.Write(h, obj + 0x110, new byte[] { 0 });
            if (write && BitConverter.ToInt32(k, 0) == 0 && broken) GameMem.Write(h, obj + 0x12c, BitConverter.GetBytes(1));
            return true;
        }
        if (n == "arwing_state.vscript") {
            // Wing health: two floats (+0x1f0, +0x1f4), 60 each; every hit takes 20, 0 = broken wing.
            byte[] pl = GameMem.Read(h, obj + 0x98, 4), w1 = GameMem.Read(h, obj + 0x1f0, 4), w2 = GameMem.Read(h, obj + 0x1f4, 4);
            if (pl == null || w1 == null || w2 == null || BitConverter.ToSingle(pl, 0) == 0f) return false;
            float a = BitConverter.ToSingle(w1, 0), b = BitConverter.ToSingle(w2, 0);
            broken = (a < 60f && a > -1f) || (b < 60f && b > -1f);
            if (write && a < 60f && a > -1f) GameMem.Write(h, obj + 0x1f0, BitConverter.GetBytes(60f));
            if (write && b < 60f && b > -1f) GameMem.Write(h, obj + 0x1f4, BitConverter.GetBytes(60f));
            return true;
        }
        if (n == "arwing_controller.vscript") {
            byte[] f = GameMem.Read(h, obj + 0x1f4, 4);
            if (f == null) return false;
            if (write && BitConverter.ToInt32(f, 0) == 0) GameMem.Write(h, obj + 0x1f4, BitConverter.GetBytes(1));
            return true;
        }
        if (n == "arwing_broken_wing_effect.vscript") {
            byte[] f = GameMem.Read(h, obj + 0x98, 4), g = GameMem.Read(h, obj + 0x9c, 4), k = GameMem.Read(h, obj + 0xc0, 4);
            if (f == null || g == null || k == null) return false;
            broken = BitConverter.ToInt32(f, 0) == 1;
            if (write && BitConverter.ToInt32(f, 0) == 1) GameMem.Write(h, obj + 0x98, BitConverter.GetBytes(0));
            if (write && BitConverter.ToInt32(g, 0) != 0) GameMem.Write(h, obj + 0x9c, BitConverter.GetBytes(0));
            if (write && (k[0] & 1) != 0) GameMem.Write(h, obj + 0xc0, BitConverter.GetBytes(256));
            return true;
        }
        return false;
    }

    // Sector Z Copperhead missile: a wolf.vscript object (name kept inside the type record), the
    // one copperhead_missile_display tracks. wolf.vscript also drives the teammates (max life 50)
    // and small enemies (max 24), so a missile is told apart by its max life (+0x510, 250 seen).
    // Life is the int at +0x348 (field descriptor 0x231056); it is cut to 1, so one hit kills.
    static bool IsWolf(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        if (!InGame(type)) return false;
        byte[] b = GameMem.Read(h, type + 0x14, 13);
        return b != null && Encoding.ASCII.GetString(b) == "wolf.vscript\0";
    }
    // Star Wolf (Wolfen II, Venom 2 all-range battle) are wolf.vscript objects too, with max life 100
    // (seen 2026-12-02: four objects at max 100 next to the three teammates at max 50).
    public const int MissileMin = 200, MissileMax = 1000, StarWolfMin = 100, StarWolfMax = 199;
    public static Dictionary<ulong, ulong> FindMissiles(IntPtr h) { return FindObjects(h, IsWolf); }
    public static bool KeepMissile(IntPtr h, ulong obj, ulong slot, bool write, out bool alive) {
        return KeepWolf(h, obj, slot, MissileMin, MissileMax, write, out alive);
    }
    // One-hit for a wolf.vscript object whose max life is in minMax..maxMax; others are left alone.
    public static bool KeepWolf(IntPtr h, ulong obj, ulong slot, int minMax, int maxMax, bool write, out bool alive) {
        alive = false;
        if (Pointer(h, slot) != obj || !IsWolf(h, obj)) return false;
        byte[] b = GameMem.Read(h, obj + 0x348, 4), m = GameMem.Read(h, obj + 0x510, 4);
        if (b == null || m == null) return false;
        int life = BitConverter.ToInt32(b, 0), max = BitConverter.ToInt32(m, 0);
        if (max < minMax || max > maxMax || life > max) return false;   // other kind: teammates (50) and small enemies (24) stay untouched
        alive = life > 0;
        if (write && life > 1) GameMem.Write(h, obj + 0x348, BitConverter.GetBytes(1));
        return true;
    }

    // Andross (Venom final boss). andross.vscript keeps one health int per part at +0x3e0, +0x3e4
    // and +0x3e8 (seen 2026-12-02: 200, 200 and 100 at the start, each hit took 15). Later phases
    // may spawn andross_eye.vscript, whose life int is at +0x348 (field descriptor). Every part
    // above 1 is cut to 1, so one hit breaks it. The final brain (bm_brain.vscript) is killed by
    // KillBrain below.
    static readonly int[] AndrossParts = { 0x3e0, 0x3e4, 0x3e8 };
    static string InlineName(IntPtr h, ulong obj) {
        ulong type = Pointer(h, obj);
        if (!InGame(type)) return null;
        byte[] b = GameMem.Read(h, type + 0x14, 32);
        if (b == null) return null;
        string s = Encoding.ASCII.GetString(b);
        int end = s.IndexOf('\0');
        return end < 0 ? null : s.Substring(0, end);
    }
    static bool IsAndross(IntPtr h, ulong obj) {
        string n = InlineName(h, obj);
        return n == "andross.vscript" || n == "andross_eye.vscript" || n == "bm_brain.vscript";
    }
    public static Dictionary<ulong, ulong> FindAndross(IntPtr h) { return FindObjects(h, IsAndross); }
    public static bool KeepAndross(IntPtr h, ulong obj, ulong slot, bool write, out bool alive) {
        alive = false;
        if (Pointer(h, slot) != obj) return false;
        string n = InlineName(h, obj);
        if (n == "bm_brain.vscript") return KillBrain(h, obj, write, out alive);
        int[] fields = n == "andross.vscript" ? AndrossParts
                     : n == "andross_eye.vscript" ? new int[] { 0x348 } : null;
        if (fields == null) return false;
        foreach (int f in fields) {
            byte[] b = GameMem.Read(h, obj + (ulong)f, 4);
            if (b == null) continue;
            int life = BitConverter.ToInt32(b, 0);
            if (life <= 0 || life > 1000) continue;   // broken part, or not a health value
            alive = true;
            if (write && life > 1) GameMem.Write(h, obj + (ulong)f, BitConverter.GetBytes(1));
        }
        return true;
    }

    // Final brain (bm_brain.vscript, all-range). Its hit handler only deals
    // damage when state +0x5c is below 10, float +0x418 is at least 250, +0x3ec is not 0, +0x3dc
    // is 0 and hit_no +0x64 is 1 or 2. Damage +0x68 (max 20) then comes off life +0x35c, and life
    // at 0 or below starts the death sequence (state 20). Seen 2026-12-02: one forced hit with
    // life 1 killed it. Mode +0x3c must stay 2 (run); other modes freeze the brain.
    // State 20 counts +0x3d0 up each frame; at 110 it calls the global and_level_flow object's
    // and_360_clear_turo_set, which starts the base escape. If that flow object is gone (never
    // write to it), the brain stays in state 20 forever and only a level restart recovers.
    // The state is never forced here: writes happen only while the brain's own state is below 10.
    static void WriteInt(IntPtr h, ulong addr, int v) { GameMem.Write(h, addr, BitConverter.GetBytes(v)); }
    static bool KillBrain(IntPtr h, ulong obj, bool write, out bool alive) {
        alive = false;
        byte[] d = GameMem.Read(h, obj, 0x420);
        if (d == null) return false;
        int life = BitConverter.ToInt32(d, 0x35c);
        alive = life > 0;
        if (!write || !alive || BitConverter.ToInt32(d, 0x3c) != 2) return true;   // dying or not running: hands off
        int state = BitConverter.ToInt32(d, 0x5c);
        if (state < 1 || state >= 10) return true;   // intro, transitions or death: wait for a hittable state
        if (life > 1) WriteInt(h, obj + 0x35c, 1);
        WriteInt(h, obj + 0x3dc, 0);
        WriteInt(h, obj + 0x3ec, 1);
        GameMem.Write(h, obj + 0x418, BitConverter.GetBytes(300f));
        WriteInt(h, obj + 0x68, 20);
        WriteInt(h, obj + 0x64, 1);
        if (BitConverter.ToInt32(d, 0x60) == 0) WriteInt(h, obj + 0x60, 1);
        return true;
    }

    // One-time manual write of the health value, with the same checks as the refill.
    public static bool SetHealth(IntPtr h, ulong obj, ulong slot, float value, out float written) {
        written = 0;
        float hp, max; bool restored;
        if (!Refill(h, obj, slot, false, out hp, out max, out restored) || hp <= 0) return false;
        written = Math.Max(1, Math.Min(value, max));
        return GameMem.Write(h, obj + 0xAC, BitConverter.GetBytes(written));
    }
}

// Freezes the Fichina bomb. +0x328 is the level clock (frames) that drives the voice
// countdown and detonation; +0x374 is the on-screen seconds. Both are held at the
// values seen when the countdown is first caught running.
public class BombFreeze {
    public bool Frozen;
    public int Frame, Seconds;
    ulong obj;
    int lastSeconds = -1;

    public void Reset() { Frozen = false; obj = 0; lastSeconds = -1; }

    // True when "frame" and "seconds" should be put back to Frame and Seconds.
    public bool Step(ulong current, int frame, int seconds) {
        if (current != obj) { Reset(); obj = current; }
        // A level restart resets the clock: forget the old values and never write them.
        if (Frozen && (frame < Frame || frame > Frame + 90)) { Frozen = false; lastSeconds = -1; }
        if (!Frozen) {
            int drop = lastSeconds - seconds;   // only start once the countdown is really running
            if (lastSeconds > 0 && drop >= 1 && drop <= 2 && seconds > 0 && seconds <= 600 && frame > 0) {
                Frozen = true; Frame = frame; Seconds = seconds;
            }
            lastSeconds = seconds;
        }
        return Frozen;
    }

    public void Run(IntPtr h, ulong current, ulong slot) {
        byte[] s = GameMem.Read(h, slot, 8);
        if (s == null || BitConverter.ToUInt64(s, 0) != current || !Ship.IsBomb(h, current)) return;
        byte[] f = GameMem.Read(h, current + 0x328, 4), t = GameMem.Read(h, current + 0x374, 4);
        if (f == null || t == null) return;
        int frame = BitConverter.ToInt32(f, 0), seconds = BitConverter.ToInt32(t, 0);
        if (!Step(current, frame, seconds)) return;
        if (frame != Frame) GameMem.Write(h, current + 0x328, BitConverter.GetBytes(Frame));
        if (seconds != Seconds) GameMem.Write(h, current + 0x374, BitConverter.GetBytes(Seconds));
    }
}

// Slow motion: the engine setting "sim.speed_factor" scales the speed of the whole game
// (1 = normal, 0.5 = half speed) and is read every frame. Its record is on the game's
// heap, so it is searched once per game launch. Record: +0x00 pointer to the name,
// +0x08 = 0x0000000100000003, +0x30 float value. The game keeps two such records; both are set.
public static class SimSpeed {
    [DllImport("kernel32.dll")] static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out Region r, IntPtr size);
    [StructLayout(LayoutKind.Sequential)]
    struct Region { public ulong Base, AllocBase; public uint AllocProtect, Pad0; public ulong Size; public uint State, Protect, Type, Pad1; }
    static readonly ulong Name1 = BitConverter.ToUInt64(Encoding.ASCII.GetBytes("sim.spee"), 0);
    static readonly ulong Name2 = BitConverter.ToUInt64(Encoding.ASCII.GetBytes("d_factor"), 0);
    const ulong Kind = 0x0000000100000003UL;
    const int Chunk = 0x1000000;

    static bool InGame(ulong p) { return p >= 0x7000000000UL && p < 0x8000000000UL; }

    // Reads all of the game's memory once (a few seconds): call it off the UI thread.
    public static List<ulong> Find(IntPtr h) {
        HashSet<ulong> names = new HashSet<ulong>();
        List<ulong[]> records = new List<ulong[]>();
        ulong a = 0x7000000000UL; Region r;
        while (a < 0x8000000000UL && VirtualQueryEx(h, (IntPtr)(long)a, out r, (IntPtr)Marshal.SizeOf(typeof(Region))) != IntPtr.Zero) {
            if (r.State == 0x1000 && (r.Protect & 0xEE) != 0 && (r.Protect & 0x100) == 0) {
                for (ulong o = 0; o < r.Size; o += Chunk) {
                    int n = (int)Math.Min((ulong)Chunk + 0x20, r.Size - o);   // overlap so nothing is cut at a chunk edge
                    byte[] b = GameMem.Read(h, r.Base + o, n);
                    if (b == null) continue;
                    for (int i = 0; i < Chunk && i + 0x18 <= n; i += 8) {
                        ulong q = BitConverter.ToUInt64(b, i), next = BitConverter.ToUInt64(b, i + 8);
                        if (q == Name1 && next == Name2 && b[i + 16] == 0) names.Add(r.Base + o + (ulong)i);
                        else if (next == Kind && InGame(q)) records.Add(new ulong[] { r.Base + o + (ulong)i, q });
                    }
                }
            }
            if (r.Size == 0) break;
            a = r.Base + r.Size;
        }
        List<ulong> found = new List<ulong>();
        foreach (ulong[] rec in records) if (names.Contains(rec[1])) found.Add(rec[0]);
        return found;
    }

    // False if "rec" is no longer the speed record.
    public static bool Read(IntPtr h, ulong rec, out float value) {
        value = 0;
        byte[] b = GameMem.Read(h, rec, 0x34);
        if (b == null || BitConverter.ToUInt64(b, 8) != Kind) return false;
        byte[] s = GameMem.Read(h, BitConverter.ToUInt64(b, 0), 17);
        if (s == null || BitConverter.ToUInt64(s, 0) != Name1 || BitConverter.ToUInt64(s, 8) != Name2 || s[16] != 0) return false;
        value = BitConverter.ToSingle(b, 0x30);
        return true;
    }

    public static void Write(IntPtr h, ulong rec, float value) { GameMem.Write(h, rec + 0x30, BitConverter.GetBytes(value)); }
}

public class Hold {
    public string Label, Key;
    public bool OnCampaign;
    public bool Gauge;   // boost / G-Diffuser: the game counts how much is used (0 = full bar)
    public ulong Offset;
    public int Target, Highest;
    public CheckBox Box;
    public Hold(string label, string key, bool onCampaign, ulong offset, int target, int highest) {
        Label = label; Key = key; OnCampaign = onCampaign; Offset = offset; Target = target; Highest = highest;
    }
}

class TrainerForm : Form {
    readonly Hold[] holds = {
        //       label          settings key   campaign? offset target highest
        new Hold("Hyper laser", "hyper_laser", false,    0x64,  2,     2),    // 0 single, 1 twin, 2 hyper
        new Hold("Infinite lives",    "lives_99",    true,     0x48,  99,    99),
        new Hold("Infinite bombs",     "bombs_9",     false,    0x5c,  9,     99),
        new Hold("Infinite G-Diffuser", "g_diffuser", false, 0xa0, 0, 0) { Gauge = true },
    };
    Dictionary<ulong, ulong> campaigns = new Dictionary<ulong, ulong>();
    Dictionary<ulong, ulong> bombs = new Dictionary<ulong, ulong>();
    Dictionary<ulong, ulong> managers = new Dictionary<ulong, ulong>();
    Dictionary<ulong, ulong> wingObjs = new Dictionary<ulong, ulong>();
    readonly BombFreeze bombFreeze = new BombFreeze();
    Dictionary<ulong, ulong> missiles = new Dictionary<ulong, ulong>();
    Dictionary<ulong, ulong> andross = new Dictionary<ulong, ulong>();
    readonly CheckBox bombBox, wingBox, wingsBox, missileBox, starWolfBox, androssBox, slowBox;
    const string SlowLabel = "Slow motion (50% speed)", SlowKey = "slow_motion";
    const float SlowSpeed = 0.5f;
    List<ulong> speedRecords = new List<ulong>();
    int speedPid;            // game process the records belong to
    bool slowApplied;        // the game is currently at 0.5 because of the trainer
    DateTime nextSpeedSearch = DateTime.MinValue;
    volatile bool speedSearching;           // set by the search thread
    volatile int searchPid;
    volatile List<ulong> searchResult;
    const string AndrossLabel = "One-hit Andross", AndrossKey = "one_hit_andross";
    const string MissileLabel = "One-hit Copperhead missiles", MissileKey = "one_hit_missiles";
    const string StarWolfLabel = "One-hit Star Wolf", StarWolfKey = "one_hit_star_wolf";
    const string WingLabel = "Teammates take no damage", WingKey = "teammates_no_damage";
    const string WingsLabel = "Wings never break", WingsKey = "wings_never_break";
    const string BombLabel = "Freeze Fichina Bomb Timer", BombKey = "freeze_fichina_bomb";
    const string ProcessName = "recomp_main";
    const int SettleMs = 1500;   // wait this long after a new ship appears before writing

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    static readonly Color Back = ColorTranslator.FromHtml("#1e1e1e"), Fore = ColorTranslator.FromHtml("#e6e6e6"),
        Dim = ColorTranslator.FromHtml("#9a9a9a"), Green = ColorTranslator.FromHtml("#4ec96b"), Amber = ColorTranslator.FromHtml("#e0b341");

    // The tick box is remembered here, so the cheat stays on the next time.
    static readonly string SettingsFile = Path.Combine(Application.StartupPath, "space_animals_trainer.ini");

    readonly Label gameLabel, status;
    readonly CheckBox health;
    readonly TextBox valueBox;
    readonly Label prefix, suffix;
    bool editing;   // true while the health number is being typed
    readonly TextBox hitsBox;
    readonly Label hitsLabel, hitsNote;
    bool hitsEditing;   // true while the hit count is being typed
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    IntPtr handle = IntPtr.Zero, gameWindow = IntPtr.Zero;
    int gamePid, restores;
    Dictionary<ulong, ulong> ships = new Dictionary<ulong, ulong>();
    string shipKey = "";
    DateTime nextGameCheck = DateTime.MinValue, nextShipSearch = DateTime.MinValue, armedAt = DateTime.MaxValue;

    TrainerForm() {
        SuspendLayout();
        Text = "Space Animals Trainer";
        BackColor = Back; ForeColor = Fore;
        Font = new Font("Segoe UI", 11);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;   // layout is scaled once, below
        ClientSize = new Size(380, 180 + 36 * (holds.Length + 8));
        Label title = AddLabel("SPACE ANIMALS TRAINER", 15, 30, Fore);
        title.Font = new Font("Segoe UI", 14, FontStyle.Bold);
        gameLabel = AddLabel("Waiting for the game...", 52, 24, Dim);
        health = new CheckBox { Text = "Infinite health", ForeColor = Fore, Location = new Point(22, 90), Size = new Size(340, 30) };
        health.Checked = LoadSetting("infinite_health");
        Controls.Add(health);
        status = AddLabel("", 128, 34, Dim);
        prefix = AddLabel("", 128, 28, Green); prefix.Width = 46;
        valueBox = new TextBox { MaxLength = 4, Location = new Point(68, 126), Size = new Size(52, 28), TextAlign = HorizontalAlignment.Center,
            BackColor = ColorTranslator.FromHtml("#2d2d2d"), ForeColor = Fore, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(valueBox);
        suffix = AddLabel("", 128, 28, Green); suffix.Left = 126; suffix.Width = 244;
        ShowRow(false);
        // Hit counter row: shows the current hits; click the number, type, press Enter to set it.
        hitsLabel = AddLabel("Hits:", 168, 28, Fore); hitsLabel.Width = 46;
        hitsBox = new TextBox { MaxLength = 5, Location = new Point(68, 166), Size = new Size(64, 28), TextAlign = HorizontalAlignment.Center,
            BackColor = ColorTranslator.FromHtml("#2d2d2d"), ForeColor = Fore, BorderStyle = BorderStyle.FixedSingle, Text = "--" };
        Controls.Add(hitsBox);
        hitsNote = AddLabel("", 168, 28, Dim); hitsNote.Left = 138; hitsNote.Width = 232;
        int y = 206;
        foreach (Hold hold in holds) {
            hold.Box = new CheckBox { Text = hold.Label, ForeColor = Fore, Location = new Point(22, y), Size = new Size(340, 30), Checked = LoadSetting(hold.Key) };
            Controls.Add(hold.Box);
            hold.Box.Click += delegate { Clicked(); };
            y += 36;
        }
        bombBox = new CheckBox { Text = BombLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(BombKey) };
        Controls.Add(bombBox);
        bombBox.Click += delegate { Clicked(); };
        y += 36;
        wingBox = new CheckBox { Text = WingLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(WingKey) };
        Controls.Add(wingBox);
        wingBox.Click += delegate { Clicked(); };
        y += 36;
        wingsBox = new CheckBox { Text = WingsLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(WingsKey) };
        Controls.Add(wingsBox);
        wingsBox.Click += delegate { Clicked(); };
        y += 36;
        missileBox = new CheckBox { Text = MissileLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(MissileKey) };
        Controls.Add(missileBox);
        missileBox.Click += delegate { Clicked(); };
        y += 36;
        starWolfBox = new CheckBox { Text = StarWolfLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(StarWolfKey) };
        Controls.Add(starWolfBox);
        starWolfBox.Click += delegate { Clicked(); };
        y += 36;
        androssBox = new CheckBox { Text = AndrossLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(AndrossKey) };
        Controls.Add(androssBox);
        androssBox.Click += delegate { Clicked(); };
        y += 36;
        slowBox = new CheckBox { Text = SlowLabel, ForeColor = Fore, Location = new Point(22, y), Size = new Size(350, 30), Checked = LoadSetting(SlowKey) };
        Controls.Add(slowBox);
        slowBox.Click += delegate { Clicked(); };
        FormClosing += delegate { RestoreSpeed(); };
        ResumeLayout(false);
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale(new SizeF(g.DpiX / 96f, g.DpiY / 96f));
        // Open on a second monitor if there is one (centered), so it does not cover the game.
        foreach (Screen screen in Screen.AllScreens) {
            if (screen.Primary) continue;
            Rectangle area = screen.WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            break;
        }
        // The game ignores the controller unless its window is focused, so give focus back.
        health.Click += delegate { Clicked(); };
        // Typing needs the trainer to be the active window, so activate it only for the text box.
        // Click the number, type, press Enter (Esc cancels).
        valueBox.MouseDown += delegate {
            bool first = !editing;
            editing = true;
            SetForegroundWindow(Handle); valueBox.Focus();
            if (first) valueBox.SelectAll();
        };
        valueBox.KeyDown += delegate(object o, KeyEventArgs e) {
            if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape) return;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Enter) ApplyValue();
            EndEdit();
        };
        hitsBox.MouseDown += delegate {
            bool first = !hitsEditing;
            hitsEditing = true;
            SetForegroundWindow(Handle); hitsBox.Focus();
            if (first) hitsBox.SelectAll();
        };
        hitsBox.KeyDown += delegate(object o, KeyEventArgs e) {
            if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape) return;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Enter) ApplyHits();
            hitsEditing = false;
            EndEdit();
        };
        Deactivate += delegate { editing = false; hitsEditing = false; };
        timer.Interval = 15;
        timer.Tick += delegate { Tick(); };
        timer.Start();
    }

    void ApplyValue() {
        int value;
        if (!int.TryParse(valueBox.Text.Trim(), out value) || value < 1) return;
        if (gamePid == 0 || DateTime.Now < armedAt) return;
        foreach (KeyValuePair<ulong, ulong> s in ships) {
            float written;
            Ship.SetHealth(handle, s.Key, s.Value, value, out written);
        }
    }

    void ApplyHits() {
        int value;
        if (!int.TryParse(hitsBox.Text.Trim(), out value) || value < 0 || value > 99999) return;
        if (gamePid == 0 || DateTime.Now < armedAt) return;
        foreach (KeyValuePair<ulong, ulong> s in ships) {
            int now;
            Ship.Hits(handle, s.Key, s.Value, value, out now);
        }
    }

    // Shows the player's current hit count ("--" until a ship is found).
    void RunHits() {
        int shown = -1;
        foreach (KeyValuePair<ulong, ulong> s in ships) {
            int v;
            if (Ship.Hits(handle, s.Key, s.Value, -1, out v)) shown = v;
        }
        bool row = shown >= 0;
        if (!row) hitsEditing = false;
        string text = row ? shown.ToString() : "--";
        if (!hitsEditing && hitsBox.Text != text) hitsBox.Text = text;
        Put(hitsNote, row ? "click, type, Enter to set" : "waiting for your ship", Dim);
    }

    void EndEdit() {
        editing = false;
        if (gameWindow != IntPtr.Zero) SetForegroundWindow(gameWindow);   // controller works again
    }

    // Shows either the health row or a plain status message.
    void ShowRow(bool row) {
        prefix.Visible = valueBox.Visible = suffix.Visible = row;
        if (status != null) status.Visible = !row;
    }

    static bool LoadSetting(string key) {
        try { return File.ReadAllText(SettingsFile).Contains(key + "=1"); } catch { return false; }
    }

    void SaveSettings() {
        string text = "infinite_health=" + (health.Checked ? "1" : "0") + "\r\n";
        foreach (Hold hold in holds) text += hold.Key + "=" + (hold.Box.Checked ? "1" : "0") + "\r\n";
        text += BombKey + "=" + (bombBox.Checked ? "1" : "0") + "\r\n";
        text += WingKey + "=" + (wingBox.Checked ? "1" : "0") + "\r\n";
        text += WingsKey + "=" + (wingsBox.Checked ? "1" : "0") + "\r\n";
        text += MissileKey + "=" + (missileBox.Checked ? "1" : "0") + "\r\n";
        text += StarWolfKey + "=" + (starWolfBox.Checked ? "1" : "0") + "\r\n";
        text += AndrossKey + "=" + (androssBox.Checked ? "1" : "0") + "\r\n";
        text += SlowKey + "=" + (slowBox.Checked ? "1" : "0") + "\r\n";
        try { File.WriteAllText(SettingsFile, text); } catch { }
    }

    void Clicked() {
        SaveSettings();
        if (gameWindow != IntPtr.Zero) SetForegroundWindow(gameWindow);
    }

    // Applies the number cheats and shows each current value next to its box.
    void RunHolds(bool armed) {
        foreach (Hold hold in holds) {
            string shown = null;
            foreach (KeyValuePair<ulong, ulong> o in hold.OnCampaign ? campaigns : ships) {
                int value;
                if (Ship.HoldValue(handle, o.Key, o.Value, hold, armed && hold.Box.Checked, out value)) shown = value.ToString() + (hold.Gauge ? "% full" : "");
            }
            string text = hold.Label + (shown == null ? "" : "   (now: " + shown + ")");
            if (hold.Box.Text != text) hold.Box.Text = text;
        }
    }

    void RunWingmen(bool armed) {
        int count = 0;
        foreach (KeyValuePair<ulong, ulong> o in ships) {
            bool wing;
            Ship.KeepWingman(handle, o.Key, o.Value, armed && wingBox.Checked, out wing);
            if (wing) count++;
        }
        foreach (KeyValuePair<ulong, ulong> o in managers) Ship.KeepManager(handle, o.Key, o.Value, armed && wingBox.Checked);
        string text = WingLabel + (wingBox.Checked && count > 0 ? "   (" + count + " found)" : "");
        if (wingBox.Text != text) wingBox.Text = text;
    }

    void RunWings(bool armed) {
        bool any = false;
        foreach (KeyValuePair<ulong, ulong> o in wingObjs) {
            bool broken;
            Ship.KeepWings(handle, o.Key, o.Value, armed && wingsBox.Checked, out broken);
            any |= broken;
        }
        string text = WingsLabel + (any && !wingsBox.Checked ? "   (wing broken)" : "");
        if (wingsBox.Text != text) wingsBox.Text = text;
    }

    void RunMissiles(bool armed) {
        int alive = 0;
        foreach (KeyValuePair<ulong, ulong> o in missiles) {
            bool live;
            Ship.KeepMissile(handle, o.Key, o.Value, armed && missileBox.Checked, out live);
            if (live) alive++;
        }
        string text = MissileLabel + (alive > 0 ? "   (" + alive + " flying)" : "");
        if (missileBox.Text != text) missileBox.Text = text;
        alive = 0;
        foreach (KeyValuePair<ulong, ulong> o in missiles) {
            bool live;
            Ship.KeepWolf(handle, o.Key, o.Value, Ship.StarWolfMin, Ship.StarWolfMax, armed && starWolfBox.Checked, out live);
            if (live) alive++;
        }
        text = StarWolfLabel + (alive > 0 ? "   (" + alive + " flying)" : "");
        if (starWolfBox.Text != text) starWolfBox.Text = text;
    }

    void RunAndross(bool armed) {
        bool alive = false;
        foreach (KeyValuePair<ulong, ulong> o in andross) {
            bool live;
            Ship.KeepAndross(handle, o.Key, o.Value, armed && androssBox.Checked, out live);
            if (live) alive = true;
        }
        string text = AndrossLabel + (alive ? "   (boss found)" : "");
        if (androssBox.Text != text) androssBox.Text = text;
    }

    // Slow motion: the speed records are searched once per game launch on a background
    // thread (the search reads all of the game's memory), then held at 0.5 while ticked.
    // Unticking puts back normal speed (1.0), but only if the value is still the trainer's 0.5.
    void RunSlow(DateTime now) {
        if (speedPid != gamePid) { speedPid = gamePid; speedRecords = new List<ulong>(); slowApplied = false; nextSpeedSearch = DateTime.MinValue; }
        List<ulong> result = searchResult;
        if (result != null) {
            searchResult = null;
            if (searchPid == gamePid) { speedRecords = result; if (result.Count == 0) nextSpeedSearch = now.AddSeconds(5); }
        }
        bool want = slowBox.Checked;
        string note = "";
        if (want || slowApplied) {
            List<ulong> live = new List<ulong>();
            foreach (ulong rec in speedRecords) {
                float v;
                if (!SimSpeed.Read(handle, rec, out v)) continue;
                live.Add(rec);
                if (want && v != SlowSpeed) SimSpeed.Write(handle, rec, SlowSpeed);
                else if (!want && v == SlowSpeed) SimSpeed.Write(handle, rec, 1f);
            }
            if (live.Count != speedRecords.Count) speedRecords = live;
            slowApplied = want && live.Count > 0;
            if (want) {
                if (live.Count > 0) note = "   (on)";
                else if (speedSearching) note = "   (searching...)";
                else if (now >= nextSpeedSearch) { StartSpeedSearch(); note = "   (searching...)"; }
                else note = "   (not found yet)";
            }
        }
        string text = SlowLabel + note;
        if (slowBox.Text != text) slowBox.Text = text;
    }

    void StartSpeedSearch() {
        speedSearching = true;
        int pid = gamePid;
        System.Threading.Thread t = new System.Threading.Thread(delegate () {
            List<ulong> found = new List<ulong>();
            IntPtr h = GameMem.Open(pid);   // own handle: the main one is closed if the game exits
            if (h != IntPtr.Zero) {
                try { found = SimSpeed.Find(h); } catch { }
                GameMem.Close(h);
            }
            searchPid = pid;
            searchResult = found;
            speedSearching = false;
        });
        t.IsBackground = true;
        t.Priority = System.Threading.ThreadPriority.BelowNormal;
        t.Start();
    }

    // Normal speed back when the trainer closes with slow motion on.
    void RestoreSpeed() {
        if (!slowApplied || handle == IntPtr.Zero) return;
        foreach (ulong rec in speedRecords) {
            float v;
            if (SimSpeed.Read(handle, rec, out v) && v == SlowSpeed) SimSpeed.Write(handle, rec, 1f);
        }
        slowApplied = false;
    }

    void RunBomb() {
        if (!bombBox.Checked) bombFreeze.Reset();
        else foreach (KeyValuePair<ulong, ulong> o in bombs) bombFreeze.Run(handle, o.Key, o.Value);
        string text = BombLabel;
        if (bombBox.Checked && bombs.Count > 0) text += bombFreeze.Frozen ? "  (at " + bombFreeze.Seconds + " s)" : "  (waiting)";
        if (bombBox.Text != text) bombBox.Text = text;
    }

    Label AddLabel(string text, int y, int height, Color color) {
        Label l = new Label { Text = text, ForeColor = color, Location = new Point(20, y), Size = new Size(340, height) };
        Controls.Add(l);
        return l;
    }

    // The game reads the controller only while its window is the active one, so the
    // trainer must never become active: not when it opens, not when it is clicked.
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000; return p; }   // WS_EX_NOACTIVATE
    }
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4);   // dark title bar
    }

    static void Put(Label l, string text, Color color) {
        if (l.Text != text) l.Text = text;
        if (l.ForeColor != color) l.ForeColor = color;
    }

    void ForgetShips() {
        ships.Clear(); missiles.Clear(); andross.Clear(); wingObjs.Clear(); managers.Clear(); campaigns.Clear(); bombs.Clear(); bombFreeze.Reset(); shipKey = ""; nextShipSearch = DateTime.MinValue; armedAt = DateTime.MaxValue;
    }

    void ResetGame() {
        if (handle != IntPtr.Zero) GameMem.Close(handle);
        handle = IntPtr.Zero; gameWindow = IntPtr.Zero; gamePid = 0; restores = 0;
        ForgetShips();
    }

    void CheckGame() {
        Process[] games = Process.GetProcessesByName(ProcessName);
        if (games.Length == 0) {
            if (gamePid != 0) ResetGame();
            Put(gameLabel, "Waiting for the game...", Dim);
            return;
        }
        if (games[0].Id != gamePid) {
            ResetGame();
            handle = GameMem.Open(games[0].Id);
            if (handle == IntPtr.Zero) { Put(gameLabel, "Cannot open the game process.", Amber); return; }
            gamePid = games[0].Id;
            SetForegroundWindow(games[0].MainWindowHandle);
        }
        gameWindow = games[0].MainWindowHandle;
        Put(gameLabel, "Game detected", Green);
    }

    void Tick() {
        DateTime now = DateTime.Now;
        if (now >= nextGameCheck) { CheckGame(); nextGameCheck = now.AddMilliseconds(500); }
        if (gamePid == 0) {
            ForgetShips();
            RunHits();
            Put(status, health.Checked ? "Infinite health is on. Start the game." : "Tick the box to turn it on.", Dim);
            editing = false; ShowRow(false);
            return;
        }
        if (now >= nextShipSearch) {
            ships = Ship.Find(handle);
            campaigns = Ship.FindCampaign(handle);
            bombs = Ship.FindBomb(handle);
            wingObjs = Ship.FindWings(handle);
            managers = Ship.FindManagers(handle);
            missiles = Ship.FindMissiles(handle);
            andross = Ship.FindAndross(handle);
            List<ulong> keys = new List<ulong>(ships.Keys);
            keys.Sort();
            string key = string.Join(",", keys.ConvertAll(k => k.ToString("x")).ToArray());
            if (key != shipKey) { shipKey = key; armedAt = now.AddMilliseconds(SettleMs); }
            nextShipSearch = now.AddMilliseconds(500);
        }
        RunHolds(now >= armedAt);
        RunBomb();
        RunWingmen(now >= armedAt);
        RunWings(now >= armedAt);
        RunMissiles(now >= armedAt);
        RunAndross(now >= armedAt);
        RunHits();
        RunSlow(now);
        bool ready = false, found = false;
        float shownHp = 0, shownMax = 0;
        foreach (KeyValuePair<ulong, ulong> s in ships) {
            float hp, max; bool restored;
            if (!Ship.Refill(handle, s.Key, s.Value, health.Checked && now >= armedAt, out hp, out max, out restored)) continue;
            if (restored) restores++;
            found = true; ready = now >= armedAt;
            shownHp = restored ? max : hp; shownMax = max;
        }
        if (found && ready) {
            Put(prefix, health.Checked ? "ON:" : "OFF:", Green);
            string number = shownHp.ToString("0");
            if (!editing && valueBox.Text != number) valueBox.Text = number;
            Put(suffix, "/ " + shownMax.ToString("0") + "   refills: " + restores, Green);
            ShowRow(true);
        } else {
            editing = false; ShowRow(false);
            if (found) Put(status, "Ship found, getting ready...", Green);
            else Put(status, "Waiting for your ship. Get into a level.", Amber);
        }
    }

    [STAThread]
    static void Main() {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.Run(new TrainerForm());
    }
}
