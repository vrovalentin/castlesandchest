using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.Core
{
    /// <summary>
    /// Meta rules: storage, chests, merging, building the castle, runs, daily gift.
    /// Port of the meta part of prototype/core.js. Holds no state of its own; everything is in GameState.
    /// </summary>
    public sealed class GameLogic
    {
        public readonly Catalog Catalog;
        public Rules Rules => Catalog.Rules;

        private readonly bool _residentOrders;

        public GameLogic(Catalog catalog, bool residentOrders = true)
        {
            Catalog = catalog;
            _residentOrders = residentOrders;
        }

        public GameState NewGame(bool guided = false)
        {
            var s = new GameState
            {
                CastleIndex = 0,
                Filled = new bool[Catalog.Castles[0].Slots.Length],
            };
            foreach (var p in Catalog.Parts) s.Inventory[p.Id] = 0;
            // Starting gift so the build screen is not empty.
            s.Tutorial = guided ? TutorialStep.OpenChest : TutorialStep.None;
            if (guided) s.Chests.Add(new Chest(0, 1, "clay"));
            else
            {
                s.Chests.Add(new Chest(0, 2));
                s.Chests.Add(new Chest(1, 1));
            }
            s.Opts.Moves = Catalog.Castles[0].Moves;
            return s;
        }

        public CastleInfo CastleOf(GameState s) => Catalog.Castles[Math.Min(s.CastleIndex, Catalog.Castles.Count - 1)];

        /// <summary>Open slots of this part minus what is already in storage. Negative = surplus.</summary>
        public int Need(GameState s, string partId)
        {
            var slots = CastleOf(s).Slots;
            int n = 0;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] == partId && !s.Filled[i]) n++;
            return n - s.Count(partId);
        }

        /// <summary>What the castle still lacks after counting storage, in building order: the next part first.</summary>
        public List<PartCount> Missing(GameState s)
        {
            var output = new List<PartCount>();
            var slots = CastleOf(s).Slots;
            var seen = new HashSet<string>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (s.Filled[i] || !seen.Add(slots[i])) continue;
                int n = Need(s, slots[i]);
                if (n > 0) output.Add(new PartCount(slots[i], n));
            }
            return output;
        }

        /// <summary>The option the castle needs most; random among ties.</summary>
        public string PickNeeded(GameState s, IReadOnlyList<string> options, IRandom rng)
        {
            int best = int.MinValue;
            var list = new List<string>();
            foreach (var o in options)
            {
                int n = Need(s, o);
                if (n > best) { best = n; list.Clear(); list.Add(o); }
                else if (n == best) list.Add(o);
            }
            return list[rng.Range(list.Count)];
        }

        /// <summary>
        /// Tiers a chest of colour T (tier T = color + 1) gives:
        /// ★1 one T; ★2 one T + one T−1; ★3 two T; ★4 two T + 20% premium; ★5 two T + 40% premium.
        /// Premium is one tier higher; for the top colour it is decor (6) or a figurine (7).
        /// </summary>
        public List<int> ChestTiers(Chest chest, IRandom rng)
        {
            int t = chest.Color + 1;
            var tiers = chest.Stars <= 1 ? new List<int> { t }
                : chest.Stars == 2 ? new List<int> { t, Math.Max(1, t - 1) }
                : new List<int> { t, t };
            double p = chest.Stars >= 0 && chest.Stars < Rules.PremiumChance.Length ? Rules.PremiumChance[chest.Stars] : 0;
            if (p > 0 && rng.NextDouble() < p)
            {
                if (t >= Rules.ColorTiers) tiers.Add(rng.NextDouble() < Rules.FigureShare ? 7 : 6);
                else tiers.Add(t + 1);
            }
            return tiers;
        }

        /// <summary>Opens a chest into storage. Returns the part ids it gave.</summary>
        public List<string> OpenChest(GameState s, Chest chest, IRandom rng)
        {
            var output = new List<string>();
            if (!string.IsNullOrEmpty(chest.RewardPart) && Catalog.TryGetPart(chest.RewardPart, out _))
            {
                AwardPart(s, chest.RewardPart);
                if (s.Tutorial == TutorialStep.OpenChest) s.Tutorial = TutorialStep.PlaceClay;
                output.Add(chest.RewardPart);
                return output;
            }
            var castle = CastleOf(s);
            foreach (int t in ChestTiers(chest, rng))
            {
                var options = castle.PartsOfTier(t);
                if (options.Count == 0) continue; // castle has no parts on this tier
                var id = PickNeeded(s, options, rng);
                AwardPart(s, id);
                output.Add(id);
            }
            return output;
        }

        private void AwardPart(GameState s, string id)
        {
            s.Add(id, 1);
            if (Catalog.TierOf(id) == Rules.KeepTier) s.Figures.Add(id);
        }

        /// <summary>Any 2 parts of one tier → 1 part of the next tier.</summary>
        public bool CanMerge(GameState s, string a, string b)
        {
            int ta = Catalog.TierOf(a), tb = Catalog.TierOf(b);
            if (ta == 0 || ta != tb || ta >= Rules.MaxTier) return false;
            return a == b ? s.Count(a) >= 2 : s.Count(a) >= 1 && s.Count(b) >= 1;
        }

        public bool Merge(GameState s, string a, string b, string target)
        {
            if (!CanMerge(s, a, b) || Catalog.TierOf(target) != Catalog.TierOf(a) + 1) return false;
            s.Add(a, -1); s.Add(b, -1); AwardPart(s, target);
            return true;
        }

        /// <summary>The castle is built bottom-up: the first empty slot is the only one that can be filled. -1 when done.</summary>
        public int NextSlot(GameState s) => Array.IndexOf(s.Filled, false);

        /// <summary>Fills a slot from storage. Only the next slot (see <see cref="NextSlot"/>) can be filled.</summary>
        public bool Place(GameState s, int slot)
        {
            var slots = CastleOf(s).Slots;
            if (slot < 0 || slot >= slots.Length) return false;
            var id = slots[slot];
            if (s.Filled[slot] || slot != NextSlot(s) || s.Count(id) < 1) return false;
            s.Add(id, -1);
            s.Filled[slot] = true;
            if (Catalog.TierOf(id) == Rules.KeepTier) s.Figures.Add(id);
            if (s.Tutorial == TutorialStep.PlaceClay) s.Tutorial = TutorialStep.Mine;
            s.Score += Scoring.Place(Catalog.TierOf(id));
            if (IsComplete(s) && !s.Replaying) s.Score += Scoring.Building(s.CastleIndex);
            return true;
        }

        public bool IsComplete(GameState s) => s.Filled.All(f => f);

        public bool IsLastCastle(GameState s) => !s.Replaying && s.CastleIndex >= Catalog.Castles.Count - 1;

        /// <summary>True when the frontier castle is finished (when replaying, the one waiting at home).</summary>
        public bool FrontierComplete(GameState s) => s.Replaying ? s.HomeFilled.Length > 0 && s.HomeFilled.All(f => f) : IsComplete(s);

        /// <summary>A built castle can be built again, from empty: storage and chests stay, the castle being built waits
        /// with its slots. Building it again gives the points for the parts, not for the building, and no tickets.</summary>
        public bool CanReplay(GameState s, int index)
        {
            if (index < 0 || index >= Catalog.Castles.Count) return false;
            if (s.Replaying && index == s.CastleIndex) return false;
            return index < s.Frontier || index == s.Frontier && FrontierComplete(s);
        }

        public bool StartReplay(GameState s, int index)
        {
            if (!CanReplay(s, index)) return false;
            if (!s.Replaying)
            {
                s.HomeIndex = s.CastleIndex;
                s.HomeFilled = (bool[])s.Filled.Clone();
                s.HomeRuns = s.Runs;
            }
            s.CastleIndex = index;
            s.Filled = new bool[CastleOf(s).Slots.Length];
            s.Runs = 0;
            return true;
        }

        /// <summary>Back to the castle being built, as it was left. What was placed in the replayed one stays there.</summary>
        public void EndReplay(GameState s)
        {
            if (!s.Replaying) return;
            s.CastleIndex = s.HomeIndex;
            s.Filled = new bool[CastleOf(s).Slots.Length];
            Array.Copy(s.HomeFilled, s.Filled, Math.Min(s.Filled.Length, s.HomeFilled.Length));
            s.Runs = s.HomeRuns;
            s.HomeIndex = -1;
            s.HomeFilled = Array.Empty<bool>();
            s.HomeRuns = 0;
        }

        /// <summary>What moving to the next castle will burn and keep.</summary>
        public List<string> CarryChoices(GameState s)
        {
            var available = Catalog.Parts.Where(p => p.Tier < Rules.KeepTier && s.Count(p.Id) > 0).ToList();
            if (available.Count == 0 || s.Replaying || IsLastCastle(s)) return new List<string>();
            int tier = available.Max(p => p.Tier);
            var next = Catalog.Castles[s.CastleIndex + 1].Slots;
            return available.Where(p => p.Tier == tier).OrderByDescending(p => next.Contains(p.Id)).Select(p => p.Id).ToList();
        }

        public BurnPreview PreviewBurn(GameState s, string carry = null)
        {
            var bp = new BurnPreview { Chests = s.Chests.Count };
            foreach (var p in Catalog.Parts)
            {
                int n = s.Count(p.Id);
                if (p.Tier < Rules.KeepTier) bp.Parts += n;
                else if (n > 0) bp.Kept.Add(new PartCount(p.Id, n));
            }
            if (CarryChoices(s).Contains(carry)) { bp.Parts--; bp.Kept.Add(new PartCount(carry, 1)); }
            return bp;
        }

        /// <summary>Storage below KeepTier and closed chests burn; figurines stay.</summary>
        public void NextCastle(GameState s, string carry = null)
        {
            // A castle built again: back home, nothing burns.
            if (s.Replaying) { EndReplay(s); return; }
            bool keep = CarryChoices(s).Contains(carry);
            // A new building must not resume a board (or a resident's order) from the previous one.
            if (s.Run != null) EndRun(s);
            foreach (var id in s.Inventory.Keys.ToList())
                if (Catalog.TierOf(id) < Rules.KeepTier) s.Inventory[id] = 0;
            if (keep) s.Add(carry, 1);
            s.OrderClaimed = false;
            s.Tutorial = TutorialStep.None;
            s.Chests.Clear();
            s.CastleIndex = Math.Min(s.CastleIndex + 1, Catalog.Castles.Count - 1);
            s.Filled = new bool[CastleOf(s).Slots.Length];
            s.Runs = 0;
            if (s.Tickets != int.MaxValue) s.Tickets += Rules.TicketsPerCastle;
        }

        /// <summary>True when the player can watch an ad for tickets: none left and ads left for today.</summary>
        public bool CanWatchAdForTickets(GameState s) => s.Tickets < 1;

        /// <summary>The reward for a watched ad: AdTickets tickets. False (and nothing changes) when not allowed now.</summary>
        public bool AdTickets(GameState s)
        {
            if (!CanWatchAdForTickets(s)) return false;
            s.Tickets += Rules.AdTickets;
            s.AdsToday++;
            return true;
        }

        /// <summary>A run costs one ticket. Null if there are no tickets.</summary>
        public string OrderPart(GameState s)
        {
            int slot = NextSlot(s);
            var slots = CastleOf(s).Slots;
            if (!_residentOrders || s.Replaying || s.OrderClaimed || s.Tutorial != TutorialStep.None || slot < slots.Length * 2 / 3 || slot < 0) return null;
            return Missing(s).Select(p => p.Id).FirstOrDefault(id => Catalog.TierOf(id) >= 4);
        }

        public RunState NewRun(GameState s, IRandom rng)
        {
            if (s.Tickets < 1) return null;
            if (s.Tickets != int.MaxValue) s.Tickets--;
            var castle = CastleOf(s);
            int idx = Math.Min(s.CastleIndex, Catalog.Castles.Count - 1);
            s.Run = new RunState { Board = Board.Generate(Rules, castle, rng, Rules.IceFor(idx), Rules.StonesFor(idx)), Moves = s.Opts.Moves };
            s.Runs++;
            var board = s.Run.Board;
            int col = board.Cols / 2;
            if (s.Tutorial == TutorialStep.Mine)
            {
                int row = board.Rows - 1;
                for (int x = 0; x < board.Cols; x++) board[row, x] = new Cell { Id = board.NextId++, Color = x % 2 == 0 ? 1 : 2 };
                board[row, col].Color = 0;
                board[row, col + 1].Color = 0;
                for (int x = col - 1; x <= col + 2; x++) board[row - 1, x] = new Cell { Id = board.NextId++, Color = 1 };
                board[row - 1, col] = new Cell { Id = board.NextId++, Kind = CellKind.Chest, Stars = 1, RewardPart = "clay" };
            }
            else if (OrderPart(s) is string part)
            {
                for (int depth = 0; depth < 3; depth++)
                    for (int x = col - 1; x <= col + 2; x++)
                        board[board.Rows - 1 - depth, x] = new Cell { Id = board.NextId++, Color = x == col || x == col + 1 ? depth : 3 };
                board[board.Rows - 4, col + 1] = new Cell { Id = board.NextId++, Color = 3 };
                board[board.Rows - 4, col] = new Cell { Id = board.NextId++, Kind = CellKind.Chest, Color = Math.Min(Rules.ColorTiers - 1, Catalog.TierOf(part) - 1), Stars = 1, RewardPart = part };
            }
            return s.Run;
        }

        /// <summary>One tap in the current run: spends a move, chests collected go to the player.</summary>
        public MoveResult Tap(GameState s, int r, int c, IRandom rng, Action<Phase> onPhase = null)
        {
            if (s.Run == null || s.Run.Moves <= 0) return null;
            var res = s.Run.Board.Tap(r, c, CastleOf(s), rng, onPhase);
            if (res == null) return null;
            s.Run.Moves--;
            Earn(s, Scoring.Pop(res.Size));
            Collect(s, res.Chests);
            return res;
        }

        public int ToolCount(GameState s, Tool tool) => tool switch
        {
            Tool.Broom => s.Brooms,
            Tool.Hammer => s.Hammers,
            Tool.Saw => s.Saws,
            _ => 0,
        };

        private static void AddTool(GameState s, Tool tool, int amount)
        {
            switch (tool)
            {
                case Tool.Broom: s.Brooms += amount; break;
                case Tool.Hammer: s.Hammers += amount; break;
                case Tool.Saw: s.Saws += amount; break;
            }
        }

        // The workshop opens after the tutorial. Every three completed buildings unlock another choice.
        public bool CanClaimWorkshop(GameState s)
        {
            int complete = s.Frontier + (FrontierComplete(s) ? 1 : 0);
            return s.Tutorial == TutorialStep.None && s.WorkshopClaims <= complete / 3;
        }

        public bool ClaimWorkshop(GameState s, Tool tool)
        {
            if (!CanClaimWorkshop(s) || !Enum.IsDefined(typeof(Tool), tool)) return false;
            s.WorkshopClaims++;
            AddTool(s, tool, 1);
            return true;
        }

        /// <summary>Spends a tool and leaves the move count alone.</summary>
        public MoveResult UseTool(GameState s, Tool tool, int r, int c, IRandom rng, Action<Phase> onPhase = null)
        {
            if (s.Run == null) return null;
            if (ToolCount(s, tool) < 1) return null;
            var res = s.Run.Board.UseTool(tool, r, c, CastleOf(s), rng, onPhase);
            if (res == null) return null;
            AddTool(s, tool, -1);
            Earn(s, Scoring.Pop(res.Size));
            Collect(s, res.Chests);
            return res;
        }

        private static void Collect(GameState s, List<Chest> chests)
        {
            s.Chests.AddRange(chests);
            s.Run.Got.AddRange(chests);
            foreach (var ch in chests)
            {
                Earn(s, Scoring.Chest(ch));
                if (string.IsNullOrEmpty(ch.RewardPart)) continue;
                if (s.Tutorial == TutorialStep.Mine) s.Tutorial = TutorialStep.None;
                else s.OrderClaimed = true;
            }
        }

        /// <summary>Points earned in the mine count for the run and for the total.</summary>
        private static void Earn(GameState s, int points)
        {
            s.Run.Score += points;
            s.Score += points;
        }

        /// <summary>End of a run. Chests left on the board burn unless Opts.KeepOnEnd.</summary>
        public RunSummary EndRun(GameState s)
        {
            var left = s.Run.Board.ChestsLeft();
            if (s.Opts.KeepOnEnd) Collect(s, left);
            var summary = new RunSummary { Got = s.Run.Got, Left = left.Count, Kept = s.Opts.KeepOnEnd, Score = s.Run.Score, PrevBest = s.BestRun };
            s.BestRun = Math.Max(s.BestRun, s.Run.Score);
            s.Run = null;
            return summary;
        }

        /// <summary>
        /// "Start over" during a run: a new board and full moves for one ticket.
        /// Chests that already fell stay with the player; chests on the board go as at the end of a run.
        /// Null (and nothing changes) when there is no run or no ticket.
        /// </summary>
        public RunState Restart(GameState s, IRandom rng)
        {
            if (s.Run == null || s.Tickets < 1) return null;
            EndRun(s);
            return NewRun(s, rng);
        }

        /// <summary>
        /// Once a day: brooms and hammers are added (DailyBrooms, DailyHammers), tickets topped up to DailyTickets,
        /// and the login calendar adds the gift of the streak day. Coming back the next day moves the streak on
        /// (after day 7 it starts again at 1); a missed day starts it over. Null if already given today.
        /// </summary>
        public DailyGift? DailyGrant(GameState s, string day)
        {
            if (s.DailyDay == day) return null;
            s.Streak = s.Streak >= 1 && IsDayAfter(s.DailyDay, day) ? s.Streak % Rules.Calendar.Length + 1 : 1;
            var bonus = Rules.Calendar[s.Streak - 1];
            var got = new DailyGift
            {
                Brooms = Rules.DailyBrooms + bonus.Brooms,
                Hammers = Rules.DailyHammers + bonus.Hammers,
                Tickets = Math.Max(0, Rules.DailyTickets - s.Tickets) + bonus.Tickets,
                Day = s.Streak,
            };
            s.Brooms += got.Brooms;
            s.Hammers += got.Hammers;
            if (s.Tickets != int.MaxValue) s.Tickets += got.Tickets;
            s.DailyDay = day;
            s.AdsToday = 0;
            s.ToolAdsToday = 0;
            return got;
        }

        /// <summary>True when <paramref name="next"/> is the day right after <paramref name="prev"/> (both "yyyy-MM-dd").</summary>
        public static bool IsDayAfter(string prev, string next)
        {
            const string f = "yyyy-MM-dd";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!DateTime.TryParseExact(prev, f, inv, System.Globalization.DateTimeStyles.None, out var a)) return false;
            if (!DateTime.TryParseExact(next, f, inv, System.Globalization.DateTimeStyles.None, out var b)) return false;
            return (b - a).TotalDays == 1;
        }

        /// <summary>An ad for brooms and hammers: when one of them ran out, AdToolsPerDay times a day.</summary>
        public bool CanWatchAdForTools(GameState s) => (s.Brooms < 1 || s.Hammers < 1) && s.ToolAdsToday < Rules.AdToolsPerDay;

        /// <summary>The reward for that ad: AdTools brooms and AdTools hammers. False (and nothing changes) when not allowed now.</summary>
        public bool AdTools(GameState s)
        {
            if (!CanWatchAdForTools(s)) return false;
            s.Brooms += Rules.AdTools;
            s.Hammers += Rules.AdTools;
            s.ToolAdsToday++;
            return true;
        }
    }
}
