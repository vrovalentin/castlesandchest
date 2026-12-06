using System;
using System.Collections.Generic;

namespace Game.Core
{
    // Save format: plain arrays only, so Unity's JsonUtility can write it (it cannot write dictionaries).
    // Parts are stored by id; the castle by id. Bump GameState.CurrentVersion and add a migration when the format changes.

    [Serializable]
    public sealed class SaveData
    {
        public int version;
        public TutorialStep tutorial;
        public bool tutorialGiftPending;
        public bool orderClaimed;
        public string[] figures;
        public string[] chestRewards;
        public string castleId;
        public int castleIndex;
        public string homeId = "";
        public bool[] homeFilled = Array.Empty<bool>();
        public int homeRuns;
        public string[] partIds = Array.Empty<string>();
        public int[] partCounts = Array.Empty<int>();
        public int[] chestColors = Array.Empty<int>();
        public int[] chestStars = Array.Empty<int>();
        public bool[] filled = Array.Empty<bool>();
        public int runs;
        public int brooms;
        public int hammers;
        public int saws;
        public int workshopClaims;
        public int tickets;
        public string dailyDay;
        public int adsToday;
        public int streak;
        public int toolAdsToday;
        public int built;
        public int score;
        public int bestRun;
        public int optMoves;
        public bool keepOnEnd;
        public bool hasRun;
        public RunSave run = new RunSave();
    }

    [Serializable]
    public sealed class RunSave
    {
        public int moves;
        public bool extraUsed;
        public int score;
        public int[] gotColors = Array.Empty<int>();
        public string[] gotRewards;
        public string[] cellRewards;
        public int[] gotStars = Array.Empty<int>();
        public int rows;
        public int cols;
        public int nextId;
        /// <summary>Row by row. Kind: -1 empty, 0 block, 1 chest, 2 stone. Ice: blocks under ice (may be missing in old saves).</summary>
        public int[] cellIds = Array.Empty<int>();
        public int[] cellKinds = Array.Empty<int>();
        public int[] cellColors = Array.Empty<int>();
        public int[] cellStars = Array.Empty<int>();
        public bool[] cellIce = Array.Empty<bool>();
    }

    public static class SaveMapper
    {
        public static SaveData ToSave(GameState s, Catalog cat)
        {
            var d = new SaveData
            {
                version = GameState.CurrentVersion,
                tutorial = s.Tutorial,
                tutorialGiftPending = s.TutorialGiftPending,
                orderClaimed = s.OrderClaimed,
                figures = new List<string>(s.Figures).ToArray(),
                castleIndex = s.CastleIndex,
                castleId = cat.Castles[Math.Min(s.CastleIndex, cat.Castles.Count - 1)].Id,
                filled = (bool[])s.Filled.Clone(),
                homeId = s.Replaying ? cat.Castles[Math.Min(s.HomeIndex, cat.Castles.Count - 1)].Id : "",
                homeFilled = s.Replaying ? (bool[])s.HomeFilled.Clone() : Array.Empty<bool>(),
                homeRuns = s.HomeRuns,
                runs = s.Runs,
                brooms = s.Brooms,
                hammers = s.Hammers,
                saws = s.Saws,
                workshopClaims = s.WorkshopClaims,
                tickets = s.Tickets,
                dailyDay = s.DailyDay ?? "",
                adsToday = s.AdsToday,
                streak = s.Streak,
                toolAdsToday = s.ToolAdsToday,
                built = s.Built,
                score = s.Score,
                bestRun = s.BestRun,
                optMoves = s.Opts.Moves,
                keepOnEnd = s.Opts.KeepOnEnd,
                hasRun = s.Run != null,
            };
            var ids = new List<string>();
            var counts = new List<int>();
            foreach (var kv in s.Inventory)
                if (kv.Value != 0) { ids.Add(kv.Key); counts.Add(kv.Value); }
            d.partIds = ids.ToArray();
            d.partCounts = counts.ToArray();
            SplitChests(s.Chests, out d.chestColors, out d.chestStars, out d.chestRewards);
            if (s.Run != null) d.run = ToSave(s.Run);
            return d;
        }

        private static RunSave ToSave(RunState run)
        {
            var b = run.Board;
            var r = new RunSave
            {
                moves = run.Moves,
                extraUsed = run.ExtraUsed,
                score = run.Score,
                rows = b.Rows,
                cols = b.Cols,
                nextId = b.NextId,
            };
            SplitChests(run.Got, out r.gotColors, out r.gotStars, out r.gotRewards);
            int n = b.Rows * b.Cols;
            r.cellRewards = new string[n];
            r.cellIds = new int[n]; r.cellKinds = new int[n]; r.cellColors = new int[n]; r.cellStars = new int[n]; r.cellIce = new bool[n];
            for (int y = 0; y < b.Rows; y++)
                for (int x = 0; x < b.Cols; x++)
                {
                    int i = y * b.Cols + x;
                    var c = b[y, x];
                    if (c == null) { r.cellKinds[i] = -1; continue; }
                    r.cellIds[i] = c.Id;
                    r.cellKinds[i] = c.IsChest ? 1 : c.IsStone ? 2 : 0;
                    r.cellColors[i] = c.Color;
                    r.cellStars[i] = c.Stars;
                    r.cellIce[i] = c.Ice;
                    r.cellRewards[i] = c.RewardPart ?? "";
                }
            return r;
        }

        private static void SplitChests(List<Chest> list, out int[] colors, out int[] stars, out string[] rewards)
        {
            colors = new int[list.Count];
            stars = new int[list.Count];
            rewards = new string[list.Count];
            for (int i = 0; i < list.Count; i++) { colors[i] = list[i].Color; stars[i] = list[i].Stars; rewards[i] = list[i].RewardPart ?? ""; }
        }

        private static List<Chest> JoinChests(int[] colors, int[] stars, int colorCount, string[] rewards)
        {
            var list = new List<Chest>();
            if (colors == null || stars == null) return list;
            for (int i = 0; i < Math.Min(colors.Length, stars.Length); i++)
                if (colors[i] >= 0 && colors[i] < colorCount) list.Add(new Chest(colors[i], stars[i], rewards != null && i < rewards.Length && !string.IsNullOrEmpty(rewards[i]) ? rewards[i] : null));
            return list;
        }

        /// <summary>
        /// Restores a game. Unknown part ids and broken chests are skipped. Returns null when the save
        /// is from a newer version of the game or has no castle that still exists.
        /// </summary>
        public static GameState FromSave(SaveData d, Catalog cat)
        {
            if (d == null || d.version > GameState.CurrentVersion || cat.Castles.Count == 0) return null;
            var rules = cat.Rules;
            int castle = string.IsNullOrEmpty(d.castleId) ? -1 : cat.CastleIndexOf(d.castleId);
            if (castle < 0) castle = Math.Max(0, Math.Min(d.castleIndex, cat.Castles.Count - 1));

            var s = new GameState
            {
                CastleIndex = castle,
                Tutorial = d.tutorial,
                TutorialGiftPending = d.tutorialGiftPending,
                OrderClaimed = d.orderClaimed,
                Runs = d.runs,
                Brooms = d.brooms,
                Hammers = d.hammers,
                Saws = d.version >= 4 ? Math.Max(0, d.saws) : 0,
                WorkshopClaims = d.version >= 4 ? Math.Max(0, d.workshopClaims) : 0,
                Tickets = d.tickets,
                DailyDay = string.IsNullOrEmpty(d.dailyDay) ? null : d.dailyDay,
                AdsToday = Math.Max(0, d.adsToday),
                Streak = Math.Max(0, Math.Min(d.streak, rules.Calendar.Length)),
                ToolAdsToday = Math.Max(0, d.toolAdsToday),
                Built = d.built,
                Score = Math.Max(0, d.score),
                BestRun = Math.Max(0, d.bestRun),
            };
            s.Opts.Moves = d.optMoves > 0 ? d.optMoves : cat.Castles[castle].Moves;
            s.Opts.KeepOnEnd = d.keepOnEnd;
            foreach (var p in cat.Parts) s.Inventory[p.Id] = 0;
            if (d.partIds != null && d.partCounts != null)
                for (int i = 0; i < Math.Min(d.partIds.Length, d.partCounts.Length); i++)
                    if (cat.TryGetPart(d.partIds[i], out _)) s.Inventory[d.partIds[i]] = Math.Max(0, d.partCounts[i]);
            s.Chests = JoinChests(d.chestColors, d.chestStars, rules.ColorCount, d.chestRewards);

            // If the castle got more or fewer slots since the save, keep what fits.
            int slots = cat.Castles[castle].Slots.Length;
            s.Filled = new bool[slots];
            if (d.filled != null) Array.Copy(d.filled, s.Filled, Math.Min(slots, d.filled.Length));

            // A built castle being built again: the castle waiting at home.
            int home = string.IsNullOrEmpty(d.homeId) ? -1 : cat.CastleIndexOf(d.homeId);
            if (home >= 0 && home != castle)
            {
                s.HomeIndex = home;
                s.HomeFilled = new bool[cat.Castles[home].Slots.Length];
                if (d.homeFilled != null) Array.Copy(d.homeFilled, s.HomeFilled, Math.Min(s.HomeFilled.Length, d.homeFilled.Length));
                s.HomeRuns = d.homeRuns;
            }

            if (d.figures != null)
                foreach (var id in d.figures)
                    if (!string.IsNullOrEmpty(id) && cat.TierOf(id) == rules.KeepTier) s.Figures.Add(id);
            foreach (var p in cat.Parts)
                if (p.Tier == rules.KeepTier && s.Count(p.Id) > 0) s.Figures.Add(p.Id);
            // Older saves can prove ownership from the permanent construction progress.
            for (int i = 0; i < s.Frontier; i++)
                AddBuiltFigures(s, cat, i, null);
            AddBuiltFigures(s, cat, s.Frontier, s.Replaying ? s.HomeFilled : s.Filled);
            if (s.Replaying) AddBuiltFigures(s, cat, s.CastleIndex, s.Filled);

            if (d.hasRun && d.run != null) s.Run = FromSave(d.run, rules);
            return s;
        }

        private static void AddBuiltFigures(GameState s, Catalog cat, int castle, bool[] filled)
        {
            var slots = cat.Castles[castle].Slots;
            for (int i = 0; i < slots.Length; i++)
                if ((filled == null || filled[i]) && cat.TierOf(slots[i]) == cat.Rules.KeepTier) s.Figures.Add(slots[i]);
        }

        private static RunState FromSave(RunSave r, Rules rules)
        {
            // A board of another size (rules changed) cannot be restored; the run is dropped.
            int n = rules.Rows * rules.Cols;
            if (r.rows != rules.Rows || r.cols != rules.Cols || r.cellKinds == null || r.cellKinds.Length != n
                || r.cellIds.Length != n || r.cellColors.Length != n || r.cellStars.Length != n) return null;
            var b = new Board(rules);
            int maxId = 0;
            for (int y = 0; y < b.Rows; y++)
                for (int x = 0; x < b.Cols; x++)
                {
                    int i = y * b.Cols + x;
                    if (r.cellKinds[i] < 0) continue;
                    b[y, x] = new Cell
                    {
                        Id = r.cellIds[i],
                        Kind = r.cellKinds[i] == 1 ? CellKind.Chest : r.cellKinds[i] == 2 ? CellKind.Stone : CellKind.Block,
                        Color = Math.Max(0, Math.Min(r.cellColors[i], rules.ColorCount - 1)),
                        Stars = r.cellStars[i],
                        RewardPart = r.cellRewards != null && i < r.cellRewards.Length && !string.IsNullOrEmpty(r.cellRewards[i]) ? r.cellRewards[i] : null,
                        Ice = r.cellKinds[i] == 0 && r.cellIce != null && r.cellIce.Length == n && r.cellIce[i],
                    };
                    maxId = Math.Max(maxId, r.cellIds[i]);
                }
            b.NextId = Math.Max(r.nextId, maxId + 1);
            return new RunState
            {
                Board = b,
                Moves = Math.Max(0, r.moves),
                ExtraUsed = r.extraUsed,
                Score = Math.Max(0, r.score),
                Got = JoinChests(r.gotColors, r.gotStars, rules.ColorCount, r.gotRewards),
            };
        }
    }
}
