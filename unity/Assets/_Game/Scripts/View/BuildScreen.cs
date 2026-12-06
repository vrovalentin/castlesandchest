using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Platform;
using UnityEngine;

namespace Game.View
{
    /// <summary>
    /// The build screen: castle slots, chests, storage by tier, merging 2 → 1, moving to the next castle.
    /// Drawn with IMGUI in BuildScreen.Gui.cs, laid out like the wireframe.
    /// </summary>
    public sealed partial class BuildScreen : MonoBehaviour
    {
        private GameSession _s;
        private Action _toMine;
        private GameLogic Game => _s.Game;
        private GameState State => _s.State;

        private readonly List<string> _pick = new List<string>();
        private string _message;
        private float _messageUntil;
        private bool _donePanel;
        /// <summary>When the building was finished: the show of the finished building counts from here.</summary>
        private float _doneAt;
        private bool _askStartOver;
        private bool _settingsOpen;
        private bool _albumOpen;
        private Vector2 _albumScroll;
        private string _albumFigure;
        private string _carryPart;
        /// <summary>The login calendar, shown when today's gift was just given.</summary>
        private bool _calendarOpen;
        /// <summary>The part last made by merging, and when, for its pop in the storage window.</summary>
        private string _mergedId;
        private float _mergedAt = -9;
        // IMGUI must not change what it draws in the middle of an event, so clicks run on the next Update.
        private Action _pending;

        private void Later(Action a, bool click = true)
        {
            if (click) Sfx.Play("click");
            _pending += a;
        }

        private void Update()
        {
            var p = _pending;
            _pending = null;
            p?.Invoke();
            TickPlace();
        }

        public void Init(GameSession session, Action toMine)
        {
            _s = session;
            ShowDailyGift();
            _toMine = toMine;
        }

        public void ShowDailyGift()
        {
            if (State.Tutorial == TutorialStep.None && (_s.NewGift.HasValue || State.TutorialGiftPending)) _calendarOpen = true;
        }

        // ---------- actions (public for tests) ----------

        /// <summary>Opens chests (all when index is null). Returns the part ids they gave.</summary>
        public List<string> OpenChests(int? index = null)
        {
            Pointer.MarkDone("chest");
            var got = new List<string>();
            var list = index.HasValue ? new List<int> { index.Value } : Enumerable.Range(0, State.Chests.Count).Reverse().ToList();
            int opened = 0, firstColor = 0, bestStars = 0;
            foreach (int i in list)
            {
                if (i < 0 || i >= State.Chests.Count) continue;
                var ch = State.Chests[i];
                State.Chests.RemoveAt(i);
                if (opened == 0 || ch.Stars > bestStars) { firstColor = ch.Color; bestStars = ch.Stars; }
                opened++;
                got.AddRange(Game.OpenChest(State, ch, _s.Rng));
            }
            _s.Save();
            if (got.Count > 0)
            {
                _reward = new Reward { Color = firstColor, Stars = bestStars, Chests = opened, Parts = got, Since = Time.time };
                Sfx.Play("rattle");
            }
            return got;
        }

        public bool PlaceSlot(int slot) => PlaceSlot(slot, false);

        /// <summary>Places the part of a slot. <paramref name="quiet"/>: the placing show makes its own sounds and opens the finished building after the drop.</summary>
        private bool PlaceSlot(int slot, bool quiet)
        {
            var slots = Game.CastleOf(State).Slots;
            var id = slots[slot];
            if (State.Filled[slot]) return false;
            int next = Game.NextSlot(State);
            if (slot != next)
            {
                Say(Loc.F("Замок строится снизу вверх. Сначала: {0}.", Game.Catalog.NameOf(slots[next]).ToLowerInvariant()));
                return false;
            }
            if (!Game.Place(State, slot))
            {
                Say(Loc.F("{0}: нет на складе. {1}", Game.Catalog.NameOf(id), WhereFrom(id)));
                return false;
            }
            _placedSlot = slot;
            _placedAt = Time.time;
            _s.Save();
            if (!quiet) { Sfx.Play(PlaceSound); Sfx.Play("thud", 0.45f); Haptics.Tap(20); }
            Pointer.MarkDone("place");
            if (Game.IsComplete(State))
            {
                if (!State.Replaying) State.Built++;
                _s.Save();
                if (quiet) _doneDueAt = Time.time + DropTime + 0.45f;
                else { _donePanel = true; _doneAt = Time.time; Sfx.Play("fanfare"); }
            }
            return true;
        }

        /// <summary>A tap on a slot of the castle drawing: a built part says its name, any other is placed if it can be.</summary>
        public bool TapSlot(int slot)
        {
            var slots = Game.CastleOf(State).Slots;
            if (slot < 0 || slot >= slots.Length) return false;
            if (State.Filled[slot])
            {
                Say(Loc.F("{0}: уже на месте.", Game.Catalog.NameOf(slots[slot])));
                return false;
            }
            return PlaceSlot(slot);
        }

        /// <summary>Places parts in building order while storage has the next one. Returns how many were placed.</summary>
        public int PlaceAll()
        {
            int n = 0;
            for (int i = Game.NextSlot(State); i >= 0 && State.Count(Game.CastleOf(State).Slots[i]) > 0 && PlaceSlot(i); i = Game.NextSlot(State)) n++;
            return n;
        }

        public bool Merge(string a, string b, string target)
        {
            if (!Game.Merge(State, a, b, target)) return false;
            _pick.Clear();
            _s.Save();
            Sfx.Play("merge");
            Haptics.Tap(30);
            _mergedId = target;
            _mergedAt = Time.time;
            Say(Loc.F("Собрано: {0}", Game.Catalog.NameOf(target)));
            return true;
        }

        public void NextCastle()
        {
            bool replay = State.Replaying;
            if (Game.IsLastCastle(State)) _s.RestartDemo();
            else { Game.NextCastle(State, _carryPart ?? Game.CarryChoices(State).FirstOrDefault()); _s.Save(); }
            // A natural break between castles: the store may show a fullscreen ad here.
            Sdk.Interstitial();
            _donePanel = false;
            _carryPart = null;
            _storageOpen = false;
            _chestsOpen = false;
            ResetPlacing();
            _pick.Clear();
            // The map shows where the next building goes: its pale picture appears and its resident asks for it.
            OpenMap(reveal: !replay);
        }

        /// <summary>
        /// Tickets for a rewarded ad when they ran out. The tickets come once the ad was watched to the end
        /// (at once in the editor). False when no ad is allowed now.
        /// </summary>
        public bool WatchAdForTickets()
        {
            if (!Game.CanWatchAdForTickets(State)) return false;
            Sdk.Rewarded(() =>
            {
                if (!Game.AdTickets(State)) return;
                _s.Save();
                Sfx.Play("collect");
                Say(Loc.F("+{0} билета за рекламу. Можно добывать!", Game.Rules.AdTickets));
            }, () => Say(AdFailed));
            return true;
        }

        /// <summary>Shown when a rewarded ad did not load or was closed early.</summary>
        public static string AdFailed => Loc.T("Реклама не досмотрена, награды нет. Попробуй ещё раз чуть позже.");

        /// <summary>Shows the «Начать сначала?» window.</summary>
        public void AskStartOver() => _askStartOver = true;

        public bool StartOverPanel => _askStartOver;

        /// <summary>The back button: closes the open window. False when nothing was open.</summary>
        public bool Back()
        {
            if (_workshopOpen) { _workshopOpen = false; return true; }
            if (_albumOpen) { _albumOpen = false; return true; }
            if (_mapOpen) { CloseMap(); return true; }
            if (_reward != null) { CloseReward(); return true; }
            if (_settingsOpen) { _settingsOpen = false; return true; }
            if (_askStartOver) { _askStartOver = false; return true; }
            if (_partHelpOpen) { _partHelpOpen = false; return true; }
            if (_storageOpen) { _storageOpen = false; _pick.Clear(); return true; }
            if (_chestsOpen) { _chestsOpen = false; return true; }
            return _donePanel;
        }

        /// <summary>Wipes all progress and goes back to the first castle.</summary>
        public void StartOver()
        {
            _s.StartOver();
            Hints.Reset();
            Pointer.Reset();
            _askStartOver = false;
            _storageOpen = false;
            _partHelpOpen = false;
            _mapOpen = false;
            ResetPlacing();
            _chestsOpen = false;
            _donePanel = false;
            _reward = null;
            _pick.Clear();
            _scroll = Vector2.zero;
            _message = null;
            _placedSlot = -1;
            _flying.Clear();
            _pulseAt.Clear();
        }

        // ---------- helpers ----------

        private string Describe(List<string> ids) =>
            string.Join(", ", ids.GroupBy(x => x).Select(g => Game.Catalog.NameOf(g.Key) + (g.Count() > 1 ? $" ×{g.Count()}" : "")));

        private string WhereFrom(string id)
        {
            int t = Game.Catalog.TierOf(id);
            var rules = Game.Rules;
            var ways = new List<string>();
            if (t > 1) ways.Add(Loc.F("собрать из 2 деталей {0}-го уровня", t - 1));
            if (t <= rules.ColorTiers) ways.Add(Loc.F("{0} сундук", Palette.BlockNames[t - 1]));
            if (t >= 6) ways.Add(Loc.F("{0} сундук на 4–5 звёзд", Palette.BlockNames[rules.ColorTiers - 1]));
            return Loc.T("Где взять: ") + string.Join(", ", ways) + ".";
        }

        private void Say(string text)
        {
            _message = text;
            _messageUntil = Time.time + 3.5f;
        }

        // ---------- windows state (drawn in BuildScreen.Gui.cs) ----------

        /// <summary>What the last opening gave; shown in a window until "Забрать".</summary>
        private sealed class Reward
        {
            public int Color, Stars, Chests;
            public List<string> Parts;
            public float Since;
            /// <summary>How far the show's sounds have got: 0 shaking, 1 opened, 1 + n parts landed.</summary>
            public int Sounded;
        }

        private Reward _reward;

        /// <summary>True while the window with what the chests gave is shown.</summary>
        public bool RewardPanel => _reward != null;

        /// <summary>Closes the window; what it showed flies down to the storage tile.</summary>
        public void CloseReward()
        {
            if (_reward == null) return;
            float now = Time.time;
            for (int i = 0; i < _rewardCells.Count; i++)
                _flying.Add(new Flight { Id = _rewardCells[i].id, From = _rewardCells[i].at, Start = now + 0.06f * i });
            foreach (var id in _reward.Parts) _pulseAt[id] = now + 0.45f;
            if (_rewardCells.Count > 0) Sfx.Play("collect", 0.55f);
            _rewardCells.Clear();
            _reward = null;
        }

        /// <summary>A part icon flying from the reward window to the storage card.</summary>
        private struct Flight
        {
            public string Id;
            public Rect From;
            public float Start;
        }

        private readonly List<Flight> _flying = new List<Flight>();
        private readonly List<(string id, Rect at)> _rewardCells = new List<(string, Rect)>();
        /// <summary>When a storage tile last got parts, for a little bounce.</summary>
        private readonly Dictionary<string, float> _pulseAt = new Dictionary<string, float>();

        /// <summary>True while the "castle built" panel is shown.</summary>
        public bool CastleDonePanel => _donePanel;

        private CastleArt _art;
        private string _artId;

        /// <summary>Layered art of the current castle, or null when it has none yet.</summary>
        public CastleArt Art
        {
            get
            {
                var castle = Game.CastleOf(State);
                if (_artId != castle.Id) { _artId = castle.Id; _art = CastleArt.Load(castle); }
                return _art;
            }
        }
    }
}
