using System;
using System.Collections.Generic;
using System.Linq;

namespace UltraGen
{
    public enum ModStage
    {
        RobloxParkour = 0,
        LongRoad = 1,
        Backrooms = 2,
        Minefield = 3,
        LavaFloor = 4,
        TowerOfHell = 5,
        FindTheButton = 6,
        MinecraftParkour = 7,
        GingerbreadHouse = 8,
        RedLightGreenLight = 9
    }

    public enum RunMode
    {
        Off = 0,
        AllInOne = 1,
        OnlyModded = 2,
        Mix = 3,
        Single = 4,
        Combo = 5
    }

    public class StageEntry
    {
        public bool Vanilla;
        public int VanillaSlot;
        public ModStage Stage;

        public static StageEntry Custom(ModStage stage) => new StageEntry { Vanilla = false, Stage = stage };
        public static StageEntry Vanilla_(int slot) => new StageEntry { Vanilla = true, VanillaSlot = slot };
    }

    public class RunPlan
    {
        public RunMode Mode;
        public int Seed;
        public int Players = 1;
        public List<StageEntry> Stages = new List<StageEntry>();

        public int Count => Stages.Count;

        public byte[] Serialize()
        {
            var list = new List<byte> { 2, (byte)Mode };
            list.AddRange(BitConverter.GetBytes(Seed));
            list.Add((byte)Math.Min(255, Stages.Count));
            foreach (var s in Stages)
            {
                list.Add((byte)(s.Vanilla ? 1 : 0));
                list.Add((byte)s.VanillaSlot);
                list.Add((byte)s.Stage);
            }
            list.Add((byte)Math.Max(1, Math.Min(20, Players)));
            return list.ToArray();
        }

        public static RunPlan Deserialize(byte[] data)
        {
            if (data == null || data.Length < 7 || (data[0] != 1 && data[0] != 2)) return null;
            var p = new RunPlan { Mode = (RunMode)data[1], Seed = BitConverter.ToInt32(data, 2), Players = 1 };
            int count = data[6];
            int o = 7;
            if (data.Length < 7 + count * 3) return null;
            for (int i = 0; i < count; i++)
            {
                bool vanilla = data[o++] != 0;
                int slot = data[o++];
                var stage = (ModStage)data[o++];
                p.Stages.Add(vanilla ? StageEntry.Vanilla_(slot) : StageEntry.Custom(stage));
            }
            if (data[0] >= 2 && data.Length > o) p.Players = Math.Max(1, Math.Min(20, (int)data[o]));
            return p;
        }
    }

    public static class StageInfo
    {
        public static readonly ModStage[] All = (ModStage[])Enum.GetValues(typeof(ModStage));
        public static int Count => All.Length;

        // Slots 1-3 (first group)
        public static readonly ModStage[] GroupA =
        {
            ModStage.RobloxParkour, ModStage.Backrooms, ModStage.Minefield,
            ModStage.TowerOfHell, ModStage.FindTheButton, ModStage.RedLightGreenLight
        };

        // Slots 4-5 (second group)
        public static readonly ModStage[] GroupB =
        {
            ModStage.LongRoad, ModStage.LavaFloor, ModStage.MinecraftParkour, ModStage.GingerbreadHouse
        };

        public static string Name(ModStage s)
        {
            int idx = (int)s;
            string key = "stage." + idx + ".name";
            string val = Loc.T(key);
            return val == key ? s.ToString() : val;
        }

        public static string Hint(ModStage s)
        {
            int idx = (int)s;
            string key = "stage." + idx + ".hint";
            string val = Loc.T(key);
            return val == key ? "" : val;
                }
    }

    public static class PlanGenerator
    {
        public static RunPlan Generate(RunMode mode, int seed, int singleBiome, int players = 1)
        {
            var plan = new RunPlan { Mode = mode, Seed = seed, Players = Math.Max(1, Math.Min(20, players)) };
            var rng = new Random(seed);
            switch (mode)
            {
                case RunMode.AllInOne:
                    plan.Stages.Add(StageEntry.Custom(ModStage.RobloxParkour));
                    plan.Stages.Add(StageEntry.Custom(ModStage.Backrooms));
                    plan.Stages.Add(StageEntry.Custom(ModStage.Minefield));
                    plan.Stages.Add(StageEntry.Custom(ModStage.TowerOfHell));
                    plan.Stages.Add(StageEntry.Custom(ModStage.FindTheButton));
                    plan.Stages.Add(StageEntry.Custom(ModStage.LongRoad));
                    plan.Stages.Add(StageEntry.Custom(ModStage.LavaFloor));
                    plan.Stages.Add(StageEntry.Custom(ModStage.MinecraftParkour));
                    plan.Stages.Add(StageEntry.Custom(ModStage.GingerbreadHouse));
                    plan.Stages.Add(StageEntry.Custom(ModStage.RedLightGreenLight));
                    break;

                case RunMode.OnlyModded:
                {
                    var a = Shuffle(StageInfo.GroupA, rng).Take(3).ToList();
                    var b = Shuffle(StageInfo.GroupB, rng).Take(2).ToList();
                    foreach (var s in a) plan.Stages.Add(StageEntry.Custom(s));
                    foreach (var s in b) plan.Stages.Add(StageEntry.Custom(s));
                    break;
                }

                case RunMode.Mix:
                {
                    var a = Shuffle(StageInfo.GroupA, rng).ToList();
                    var b = Shuffle(StageInfo.GroupB, rng).ToList();
                    int ai = 0, bi = 0;
                    bool anyCustom = false, anyVanilla = false;
                    for (int slot = 0; slot < 5; slot++)
                    {
                        // Vanilla slot 4 (Kiln) has no dedicated campfire root in all maps; never make it vanilla.
                        bool canVanilla = slot < 4;
                        bool custom = slot >= 3 ? (slot == 4 || rng.NextDouble() < 0.5) : rng.NextDouble() < 0.5;
                        if (!canVanilla) custom = true;
                        if (custom)
                        {
                            anyCustom = true;
                            plan.Stages.Add(StageEntry.Custom(slot < 3 ? a[ai++] : b[bi++]));
                        }
                        else
                        {
                            anyVanilla = true;
                            plan.Stages.Add(StageEntry.Vanilla_(slot));
                        }
                    }
                    if (!anyCustom)
                    {
                        // Force slot 0 to be a modded location
                        plan.Stages[0] = StageEntry.Custom(a[0]);
                    }
                    if (!anyVanilla && rng.NextDouble() < 0.5)
                    {
                        // keep pure-modded mix sometimes; that's fine
                    }
                    break;
                }

                case RunMode.Single:
                {
                    if (singleBiome < 0 || singleBiome > 9) singleBiome = 0;
                    plan.Stages.Add(StageEntry.Custom((ModStage)singleBiome));
                    break;
                }

                case RunMode.Combo:
                {
                    // Always start on Shore (vanilla segment 0 = Beach)
                    plan.Stages.Add(StageEntry.Vanilla_(0));

                    // Middle: all remaining base-game playable segments (slots 1..4) + all mod stages, shuffled
                    var middle = new List<StageEntry>
                    {
                        StageEntry.Vanilla_(1), // Tropics / Roots
                        StageEntry.Vanilla_(2), // Alpine / Mesa
                        StageEntry.Vanilla_(3), // Caldera
                        StageEntry.Vanilla_(4)  // The Kiln
                    };
                    foreach (var st in StageInfo.All)
                        middle.Add(StageEntry.Custom(st));

                    middle = Shuffle(middle.ToArray(), rng);
                    foreach (var entry in middle)
                        plan.Stages.Add(entry);

                    // Always end on Peak (vanilla segment 5 = Peak / Вершина)
                    plan.Stages.Add(StageEntry.Vanilla_(5));
                    break;
                }

                default:
                    return null;
            }
            return plan.Stages.Count > 0 ? plan : null;
        }

        private static List<T> Shuffle<T>(T[] src, Random rng)
        {
            var list = new List<T>(src);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                var t = list[i]; list[i] = list[j]; list[j] = t;
            }
            return list;
        }

        public static uint DeriveSeed(int seed, int stageIndex, int salt = 0)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u + (uint)(stageIndex + 1) * 2246822519u + (uint)salt * 3266489917u;
                h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
                return h;
            }
        }
    }
}
