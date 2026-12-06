using System.Collections;
using System.Linq;
using Game.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.View.Tests
{
    public class AppTests
    {
        private GameObject _go;
        private AppController _app;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            AppController.NoSaves = true;
            _go = new GameObject("App");
            _app = _go.AddComponent<AppController>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_go);
            AppController.NoSaves = false;
            yield return null;
        }

        [UnityTest]
        public IEnumerator NewGameStartsOnTheBuildScreen()
        {
            Assert.IsFalse(_app.InMine);
            Assert.IsTrue(_app.Build.enabled);
            Assert.AreEqual(2, _app.Session.State.Chests.Count, "starting gift");
            yield break;
        }

        [UnityTest]
        public IEnumerator ChestsGivePartsAndPartsGoOnTheCastle()
        {
            var s = _app.Session.State;
            var got = _app.Build.OpenChests();
            Assert.AreEqual(0, s.Chests.Count);
            Assert.GreaterOrEqual(got.Count, 2);
            Assert.IsTrue(_app.Build.RewardPanel, "the opening shows what fell out");
            _app.Build.CloseReward();
            Assert.IsFalse(_app.Build.RewardPanel);

            // Give enough clay for the foundation and place it.
            s.Inventory["clay"] = 4;
            Assert.GreaterOrEqual(_app.Build.PlaceAll(), 4);
            Assert.GreaterOrEqual(s.Filled.Count(f => f), 4);

            // A tap on «стенка» in «Осталось поставить» places one wall.
            int filled = s.Filled.Count(f => f);
            s.Inventory["wall"] = 1;
            Assert.IsTrue(_app.Build.PlacePart("wall"));
            Assert.AreEqual(filled + 1, s.Filled.Count(f => f));
            Assert.IsFalse(_app.Build.PlacePart("wall"), "none left in storage");

            // Merge 2 clay into a brick. The starting brown chest may already have given a brick.
            s.Inventory["clay"] = 2;
            s.Inventory["brick"] = 0;
            Assert.IsTrue(_app.Build.Merge("clay", "clay", "brick"));
            Assert.AreEqual(1, s.Count("brick"));
            yield break;
        }

        [UnityTest]
        public IEnumerator TappingTheCastleDrawingFindsItsParts()
        {
            var s = _app.Session.State;
            var art = CastleArt.Load(_app.Session.Game.CastleOf(s));
            Assert.IsNotNull(art);
            var r = new Rect(0, 0, 1000, 1000);
            // The foundation at the bottom left, a window in the middle, the spire on top, nothing in the corner.
            Assert.AreEqual(0, art.SlotAt(r, new Vector2(338, 904), s.Filled, 0));
            Assert.AreEqual(9, art.SlotAt(r, new Vector2(499, 447), s.Filled, 0));
            Assert.AreEqual(14, art.SlotAt(r, new Vector2(500, 92), s.Filled, 0));
            Assert.AreEqual(-1, art.SlotAt(r, new Vector2(20, 20), s.Filled, 0));

            // A tap places the next part when storage has it; a later part or a built one stays as is.
            s.Inventory["clay"] = 1;
            Assert.IsFalse(_app.Build.TapSlot(9));
            Assert.IsTrue(_app.Build.TapSlot(0));
            Assert.IsTrue(s.Filled[0]);
            Assert.IsFalse(_app.Build.TapSlot(0));
            yield break;
        }

        [UnityTest]
        public IEnumerator TheBrowserAddressCanOpenACastleToTry()
        {
            var session = _app.Session;
            session.TestStart("http://192.168.1.235:8080/");
            Assert.AreEqual(0, session.State.CastleIndex, "a plain address changes nothing");
            // The number is the place on the map: castle_2 (48 parts) is the fifth.
            session.TestStart("http://192.168.1.235:8080/?castle=5&parts");
            Assert.AreEqual(4, session.State.CastleIndex);
            Assert.AreEqual(48, session.State.Filled.Length);
            Assert.AreEqual(15, session.State.Count("clay"), "every part castle 2 needs is in storage");
            yield break;
        }

        [UnityTest]
        public IEnumerator FinishingTheCastleMovesToTheNext()
        {
            var s = _app.Session.State;
            var slots = _app.Session.Game.CastleOf(s).Slots;
            foreach (var id in slots) s.Add(id, 1);
            s.Add("dragon", 1);
            _app.Build.PlaceAll();
            Assert.IsTrue(_app.Build.CastleDonePanel);
            Assert.AreEqual(1, s.Built);
            int tickets = s.Tickets;
            yield return null;   // one frame of the finished-building show
            _app.Build.NextCastle();
            Assert.AreEqual(1, s.CastleIndex);
            Assert.AreEqual(tickets + 2, s.Tickets, "a new building gives 2 tickets");
            Assert.AreEqual(28, s.Filled.Length, "the lighthouse is next on the map");
            Assert.IsTrue(_app.Build.MapOpen, "the map opens on the next building");
            Assert.AreEqual(1, s.Count("dragon"), "figurines stay");
            yield break;
        }

        [UnityTest]
        public IEnumerator StartOverGoesBackToTheFirstCastle()
        {
            var s = _app.Session.State;
            foreach (var id in _app.Session.Game.CastleOf(s).Slots) s.Add(id, 1);
            _app.Build.PlaceAll();
            _app.Build.NextCastle();
            Assert.AreEqual(1, _app.Session.State.CastleIndex);

            _app.Build.AskStartOver();
            Assert.IsTrue(_app.Build.StartOverPanel);
            _app.Build.StartOver();
            Assert.IsFalse(_app.Build.StartOverPanel);
            var fresh = _app.Session.State;
            Assert.AreEqual(0, fresh.CastleIndex);
            Assert.AreEqual(0, fresh.Built);
            Assert.IsFalse(fresh.Filled.Any(f => f));
            Assert.AreEqual(2, fresh.Chests.Count, "starting gift again");
            Assert.Greater(fresh.Tickets, 0);
            yield break;
        }

        [UnityTest]
        public IEnumerator MineAndBackKeepsTheRun()
        {
            _app.ShowMine();
            yield return null;
            Assert.IsTrue(_app.InMine);
            var run = _app.Session.State.Run;
            Assert.IsNotNull(run);
            Assert.AreEqual(17, _app.Session.State.Tickets);

            _app.ShowBuild();
            yield return null;
            Assert.IsFalse(_app.InMine);
            _app.ShowMine();
            yield return null;
            Assert.AreSame(run, _app.Session.State.Run, "the same run continues");
            Assert.AreEqual(17, _app.Session.State.Tickets, "no second ticket");
            Assert.AreEqual(100, _app.Mine.CellViewCount);
        }

        [UnityTest]
        public IEnumerator WorkshopSawOrderAndMoveSurviveSaving()
        {
            var session = _app.Session;
            var game = session.Game;
            var s = session.State;
            s.Chests.Clear();
            Assert.IsTrue(game.ClaimWorkshop(s, Tool.Saw));
            Assert.IsFalse(game.ClaimWorkshop(s, Tool.Saw), "a gift cannot be claimed twice");
            // Restore through the same JSON format as an actual app restart.
            void Reload()
            {
                string json = JsonUtility.ToJson(SaveMapper.ToSave(session.State, game.Catalog));
                session.State = SaveMapper.FromSave(JsonUtility.FromJson<SaveData>(json), game.Catalog);
            }
            Reload();
            s = session.State;
            Assert.AreEqual(1, s.Saws);
            Assert.IsFalse(game.CanClaimWorkshop(s));
            var slots = game.CastleOf(s).Slots;
            int first = slots.Length * 2 / 3;
            for (int i = 0; i < first; i++)
            {
                s.Add(slots[i], 1);
                Assert.IsTrue(_app.Build.PlaceSlot(i));
            }
            string requested = game.OrderPart(s);
            Assert.IsNotNull(requested);
            _app.ShowMine();
            yield return null;
            var board = s.Run.Board;
            int row = board.Rows - 1, col = board.Cols / 2;
            int moves = s.Run.Moves;
            _app.Mine.Arm(Tool.Saw);
            Assert.IsTrue(_app.Mine.TryTap(row, col));
            float until = Time.realtimeSinceStartup + 10;
            while (_app.Mine.Busy && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsFalse(_app.Mine.Busy);
            Assert.Zero(s.Saws);
            Assert.AreEqual(moves, s.Run.Moves, "a saw spends no move");
            _app.ShowBuild();
            Reload();
            s = session.State;
            Assert.Zero(s.Saws, "the spent saw stays spent after reload");
            _app.ShowMine();
            yield return null;
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(_app.Mine.TryTap(row, col));
                until = Time.realtimeSinceStartup + 10;
                while (_app.Mine.Busy && Time.realtimeSinceStartup < until) yield return null;
                Assert.IsFalse(_app.Mine.Busy);
            }
            Assert.IsTrue(s.OrderClaimed);
            Assert.IsTrue(s.Chests.Any(ch => ch.RewardPart == requested));
            _app.ShowBuild();
            Reload();
            s = session.State;
            Assert.IsTrue(s.OrderClaimed);
            Assert.IsNull(game.OrderPart(s));
            Assert.Contains(requested, _app.Build.OpenChests());
            _app.Build.CloseReward();
            foreach (var id in slots.Skip(game.NextSlot(s))) s.Add(id, 1);
            _app.Build.PlaceAll();
            Assert.IsTrue(_app.Build.CastleDonePanel);
            foreach (var part in game.Catalog.Parts.Where(p => p.Tier < game.Rules.KeepTier))
                s.Inventory[part.Id] = 0;
            s.Inventory["door"] = 2;
            _app.Build.NextCastle();
            Assert.IsTrue(_app.Build.MapOpen);
            Assert.AreEqual(1, s.CastleIndex);
            Assert.AreEqual(1, s.Count("door"));
            Assert.IsNull(s.Run);
            Assert.IsFalse(s.OrderClaimed);
            Reload();
            Assert.AreEqual(1, session.State.CastleIndex);
            Assert.AreEqual(1, session.State.Count("door"));
            Assert.AreEqual(1, session.State.WorkshopClaims);
        }

        [UnityTest]
        public IEnumerator FirstCastleHasLayerArt()
        {
            var art = _app.Build.Art;
            Assert.IsNotNull(art, "castle_1 layers in Art/Resources/Castles/castle_1");
            Assert.IsNotNull(art.Base);
            Assert.IsNotNull(art.Full);
            Assert.AreEqual(17, art.Layers.Length);
            Assert.IsTrue(art.Layers.All(t => t != null), "every slot has its layer");
            Assert.IsTrue(Enumerable.Range(0, 17).Select(art.LayerRect).All(q => q.width > 0 && q.xMin >= 0 && q.yMin >= 0 && q.xMax <= 1 && q.yMax <= 1),
                "every layer sits inside the canvas of the blueprint");
            Assert.IsTrue(Enumerable.Range(0, 17).All(art.HasOutline), "every slot has an outline");

            // Every other building has its layers too; castle 2's gate is found on its own tap map.
            var game = _app.Session.Game;
            for (int i = 1; i < game.Catalog.Castles.Count; i++)
            {
                game.NextCastle(_app.Session.State);
                var castle = game.CastleOf(_app.Session.State);
                art = _app.Build.Art;
                int n = castle.Slots.Length;
                Assert.IsNotNull(art, $"{castle.Id} layers in Art/Resources/Castles/{castle.Id}");
                Assert.AreEqual(n, art.Layers.Length, castle.Id);
                Assert.IsTrue(Enumerable.Range(0, n).All(art.HasOutline), $"every slot of {castle.Id} has an outline");
                Assert.IsNotNull(MapArt.Thumb(castle.Id), $"{castle.Id} has its picture for the map");
                Assert.IsNotNull(MapArt.Silhouette(castle.Id), $"{castle.Id} has its silhouette for the map");
                if (castle.Id == "castle_2")
                    Assert.AreEqual(20, art.SlotAt(new Rect(0, 0, 1000, 1000), new Vector2(500, 780), _app.Session.State.Filled, 0));
            }
            yield return null;
        }
    }
}
