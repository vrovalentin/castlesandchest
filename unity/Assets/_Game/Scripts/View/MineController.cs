using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Platform;
using UnityEngine;

namespace Game.View
{
    /// <summary>
    /// The mine screen: one run on the board. Works on the shared GameSession and saves after every step.
    /// The HUD (MineController.Hud.cs) is IMGUI with code-drawn panels until the UI art is ready.
    /// </summary>
    public sealed partial class MineController : MonoBehaviour
    {
        private enum Mode { Play, OutOfMoves, Summary, NoTickets, ConfirmRestart, NoTools }

        public GameLogic Game => _s.Game;
        public GameState State => _s.State;
        public bool Busy { get; private set; }
        public Tool? Armed { get; private set; }
        public int CellViewCount => _view != null ? _view.Count : 0;

        private GameSession _s;
        private Action _toBuild;
        private IRandom _rng => _s.Rng;
        private BoardView _view;
        private Camera _cam;
        private Mode _mode;
        private RunSummary _summary;
        /// <summary>When the finger last went down anywhere: windows wait until it stops tapping.</summary>
        private float _lastDownAt = -10;
        /// <summary>When the board came back from a window.</summary>
        private float _playAt = -10;
        private string _toast;
        private float _toastUntil;
        private Vector2 _lastScreen;

        private void Awake()
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                camGo.transform.SetParent(transform, false);
                _cam = camGo.AddComponent<Camera>();
            }
            _cam.orthographic = true;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Palette.MineBackground;
            _cam.transform.position = new Vector3(0, 0, -10);

            _view = new GameObject("Board").AddComponent<BoardView>();
            _view.transform.SetParent(transform, false);

            var bg = GameArt.MineBackground;
            if (bg != null)
            {
                _bg = new GameObject("Background").AddComponent<SpriteRenderer>();
                _bg.transform.SetParent(transform, false);
                _bg.sprite = Sprite.Create(bg, new Rect(0, 0, bg.width, bg.height), new Vector2(0.5f, 0.5f), bg.width);
                _bg.sortingOrder = -100;
                // A little darker than the painting, so the board and the HUD stay in front.
                _bg.color = new Color(0.78f, 0.78f, 0.78f, 1);
            }
        }

        private SpriteRenderer _bg;

        // The mine painting covers the whole view, whatever the screen shape.
        private void FitBackground()
        {
            if (_bg == null) return;
            float hgt = 2 * _cam.orthographicSize, wid = hgt * _cam.aspect;
            var p = _cam.transform.position;
            _bg.transform.position = new Vector3(p.x, p.y, 5);
            float k = Mathf.Max(wid / _bg.sprite.bounds.size.x, hgt / _bg.sprite.bounds.size.y);
            _bg.transform.localScale = new Vector3(k, k, 1);
        }

        // The mine is dark; the build screen keeps the light background.
        private void OnEnable() { if (_cam != null) _cam.backgroundColor = Palette.MineBackground; }
        private void OnDisable() { if (_cam != null) _cam.backgroundColor = Palette.Background; }

        /// <summary>toBuild: what the "to the build screen" buttons do; null hides them (standalone mine).</summary>
        public void Init(GameSession session, Action toBuild)
        {
            _s = session;
            _toBuild = toBuild;
        }

        // Standalone use (a scene or test with only the mine): play on a fresh, unsaved game.
        private void Start()
        {
            if (_s != null) return;
            Init(GameSession.Create(false), null);
            Enter();
        }

        /// <summary>Show the mine: continue the current run, or start a new one for a ticket.</summary>
        public void Enter()
        {
            Armed = null;
            if (State.Run == null) { StartRun(); return; }
            _summary = null;
            _view.Bind(State.Run.Board, Game.Rules);
            _mode = State.Run.Moves > 0 ? Mode.Play : Mode.OutOfMoves;
            FitCamera();
        }

        /// <summary>A new board is live: the press that asked for it must not also pop a group on it.</summary>
        private void FreshBoard()
        {
            _playAt = Time.unscaledTime;
            _waitRelease = true;
        }

        private bool _waitRelease;

        /// <param name="fromWindow">Started by a button of a mine window: the board waits for that finger to lift.
        /// Coming in from the build screen it doesn't (that wait ate the first tap).</param>
        private void StartRun(bool fromWindow = false)
        {
            if (fromWindow) FreshBoard();
            Armed = null;
            _summary = null;
            _doubled = false;
            if (Game.NewRun(State, _rng) == null) { _mode = Mode.NoTickets; return; }
            _s.Save();
            _view.Bind(State.Run.Board, Game.Rules);
            _mode = Mode.Play;
            FitCamera();
        }

        private bool _doubled;

        // The board fills the gap the HUD leaves between the tools row and the «Добыто» panel.
        private void FitCamera()
        {
            if (State.Run == null) return;
            var b = State.Run.Board;
            _lastScreen = new Vector2(Screen.width, Screen.height);
            var area = Layout().Board;
            float s = HudScale;
            // Board tray is (Cols + 0.3) × (Rows + 0.3) units; world units per screen pixel:
            float u = Mathf.Max((b.Cols + 0.3f) / Mathf.Max(1, area.width * s), (b.Rows + 0.3f) / Mathf.Max(1, area.height * s));
            _cam.orthographicSize = Screen.height * u / 2f;
            // GUI y runs down; move the camera so the board centre lands in the middle of the area.
            float dy = area.center.y * s - Screen.height / 2f;
            float dx = area.center.x * s - Screen.width / 2f;
            _cam.transform.position = new Vector3(-dx * u, dy * u, -10);
            FitBackground();
        }

        private void Update()
        {
            if (_s == null) return;
            if (Screen.width != _lastScreen.x || Screen.height != _lastScreen.y) FitCamera();
            if (Input.GetMouseButtonDown(0)) _lastDownAt = Time.unscaledTime;
            // After a window, the board waits until the finger is lifted with nothing pressed (see FreshBoard).
            if (_waitRelease && !Input.GetMouseButton(0) && Input.touchCount == 0 && Time.unscaledTime - _playAt > 0.2f) _waitRelease = false;
            if (Busy || _mode != Mode.Play || Hints.Showing || !Input.GetMouseButtonDown(0)) return;
            if (Time.unscaledTime - _playAt < 0.5f || _waitRelease) return;
            // No hotControl check: a control left hot (after a hint or a screen switch) swallowed the first tap.
            // Nothing of the HUD overlaps the board, and TryGetCell only hits board cells.
            var world = _cam.ScreenToWorldPoint(Input.mousePosition);
            if (_view.TryGetCell(world, out int r, out int c)) TryTap(r, c);
        }

        /// <summary>A tap on cell (r, c). True if it started a move or a tool.</summary>
        public bool TryTap(int r, int c)
        {
            if (Busy || _mode != Mode.Play || State.Run == null) return false;
            var board = State.Run.Board;
            var cell = board[r, c];
            if (cell == null) return false;
            if (State.Tutorial == TutorialStep.Mine && (r != board.Rows - 1 || (c != board.Cols / 2 && c != board.Cols / 2 + 1))) return false;
            if (Armed.HasValue) return TryTool(Armed.Value, r, c);
            if (cell.IsChest) { Toast(Loc.T("Сундук не нажимается. Убери блоки под ним, и он упадёт.")); return false; }
            if (cell.IsStone) { Toast(Loc.T("Камень не взрывается. Убери блоки под ним, и он упадёт с поля.")); StartCoroutine(_view.Shake(cell.Id)); return false; }
            if (cell.Ice) { Toast(Loc.T("Блок во льду. Взорви группу рядом, и лёд треснет.")); StartCoroutine(_view.Shake(cell.Id)); return false; }
            if (board.Group(r, c).Count < 2) { StartCoroutine(_view.Shake(cell.Id)); return false; }

            bool lesson = State.Tutorial == TutorialStep.Mine;
            var frames = new List<Frame>();
            var res = Game.Tap(State, r, c, _rng, p => frames.Add(BoardView.Capture(board, p)));
            if (res == null) return false;
            // The first-run lines over the board are learned once the player makes a move.
            if (!Hints.Seen("board")) Hints.MarkSeen("board");
            else if (_obstacleLine) Hints.MarkSeen("obstacles");
            StartCoroutine(PlayThen(frames, () =>
            {
                if (lesson && State.Tutorial == TutorialStep.None) Toast(Loc.T("Сундук добыт!"));
                if (res.Chests.Count >= 2) Toast(Loc.F("Серия: {0} сундука за ход!", res.Chests.Count));
                if (State.Run.Moves <= 0) _mode = Mode.OutOfMoves;
            }));
            return true;
        }

        public void Arm(Tool tool)
        {
            if (Busy || _mode != Mode.Play || State.Tutorial == TutorialStep.Mine) return;
            if (Armed == tool) { Armed = null; return; }
            int left = Game.ToolCount(State, tool);
            if (left < 1)
            {
                if (tool == Tool.Saw) Toast(Loc.T("Пилу можно взять в мастерской на карте"));
                else if (Game.CanWatchAdForTools(State)) _mode = Mode.NoTools;
                else Toast(Loc.F("{0}: кончились, новые завтра", ToolName(tool)));
                return;
            }
            Armed = tool;
        }

        private bool TryTool(Tool tool, int r, int c)
        {
            var board = State.Run.Board;
            if (tool == Tool.Hammer && board[r, c].IsChest) { Toast(Loc.T("Молоток бьёт только блоки, сундук не разбить")); return false; }
            var frames = new List<Frame>();
            var res = Game.UseTool(State, tool, r, c, _rng, p => frames.Add(BoardView.Capture(board, p)));
            if (res == null) { Toast(Loc.T("Тут нечего убирать")); return false; }
            Armed = null;
            Sfx.Play(tool == Tool.Hammer ? "hammer" : "broom");
            StartCoroutine(PlayThen(frames, () => { if (State.Run.Moves <= 0) _mode = Mode.OutOfMoves; }));
            return true;
        }

        private IEnumerator PlayThen(List<Frame> frames, Action after)
        {
            Busy = true;
            _view.ClearHints();
            yield return _view.Play(frames);
            _view.RefreshHints();
            Busy = false;
            after?.Invoke();
            _s.Save();
        }

        private void FinishRun()
        {
            _summary = Game.EndRun(State);
            _mode = Mode.Summary;
            _s.Save();
        }

        /// <summary>The back button: closes the restart question; otherwise false, and the app goes back to the build screen.
        /// True (nothing happens) while tiles are still moving.</summary>
        public bool Back()
        {
            if (Busy) return true;
            if (_mode == Mode.ConfirmRestart) { _mode = Mode.Play; return true; }
            return false;
        }

        /// <summary>The ↻ button: ask first, since it costs a ticket.</summary>
        public void AskRestart()
        {
            if (State.Tutorial == TutorialStep.Mine) return;
            if (Busy || State.Run == null || _mode != Mode.Play) return;
            // Out of tickets: the same window offers an ad for tickets, or says new ones come tomorrow.
            if (State.Tickets < 1 && !Game.CanWatchAdForTickets(State)) { Toast(Loc.T("Билеты кончились, начать заново можно завтра")); return; }
            _mode = Mode.ConfirmRestart;
        }

        /// <summary>New board and full moves for one ticket; fallen chests stay. False without a ticket.</summary>
        public bool Restart()
        {
            if (Busy || Game.Restart(State, _rng) == null) return false;
            Armed = null;
            _summary = null;
            _doubled = false;
            _s.Save();
            _view.Bind(State.Run.Board, Game.Rules);
            _mode = Mode.Play;
            FreshBoard();
            FitCamera();
            Toast(Loc.F("Новое поле. Билетов осталось: {0}", State.Tickets));
            return true;
        }

        private void Toast(string text)
        {
            _toast = text;
            _toastUntil = Time.time + 2.5f;
        }

        private static string ToolName(Tool t) => t switch
        {
            Tool.Broom => Loc.T("Метла"),
            Tool.Hammer => Loc.T("Молоток"),
            Tool.Saw => Loc.T("Пила"),
            _ => "",
        };

        private static string Plural(int n, string one, string few, string many) => Loc.Plural(n, one, few, many);

        private string OutOfMovesText()
        {
            int left = State.Run.Board.ChestsLeft().Count;
            string s = left > 0
                ? Loc.F("На поле ещё {0} {1}. ", left, Plural(left, "сундук", "сундука", "сундуков")) + (State.Opts.KeepOnEnd ? Loc.T("Они достанутся тебе.") : Loc.T("Если закончить, они сгорят."))
                : Loc.T("Сундуков на поле не осталось.");
            if (State.Run.ExtraUsed) s += Loc.T("\nДополнительные ходы уже брали в этом забеге.");
            return s;
        }

        private void OutOfMovesButtons()
        {
            if (!State.Run.ExtraUsed && GUILayout.Button(Loc.T("+5 ходов · реклама"), _button, GUILayout.Height(76)))
                Sdk.Rewarded(() =>
                {
                    if (State.Run == null || State.Run.ExtraUsed) return;
                    State.Run.Moves += 5;
                    State.Run.ExtraUsed = true;
                    _mode = Mode.Play;
                    _s.Save();
                }, AdFailed);
            GUILayout.Space(12);
            if (GUILayout.Button(Loc.T("Закончить"), State.Run.ExtraUsed ? _button : _button2, GUILayout.Height(76))) FinishRun();
        }

        private string SummaryTitle()
        {
            int n = _summary.Got.Count * (_doubled ? 2 : 1);
            if (n > 0) return Loc.F("{0} {1}!", n, Plural(n, "сундук", "сундука", "сундуков"));
            return Loc.T("Без сундуков");
        }

        private string SummaryText()
        {
            var lines = new List<string>();
            lines.Add(_summary.NewRecord ? Loc.F("Очки: {0} · новый рекорд!", _summary.Score)
                : Loc.F("Очки: {0} · рекорд {1}", _summary.Score, Mathf.Max(_summary.PrevBest, _summary.Score)));
            if (_summary.Left > 0 && !_summary.Kept)
                lines.Add(Loc.F("{0} {1} на поле", _summary.Left, Plural(_summary.Left, "сундук сгорел", "сундука сгорели", "сундуков сгорели")));
            return string.Join("\n", lines);
        }

        private void SummaryButtons()
        {
            if (_summary.Got.Count > 0 && !_doubled && GUILayout.Button(Loc.T("Удвоить · реклама"), _button, GUILayout.Height(76)))
            {
                var got = _summary;
                Sdk.Rewarded(() =>
                {
                    if (_doubled || _summary != got) return;
                    State.Chests.AddRange(got.Got);
                    _doubled = true;
                    _s.Save();
                }, AdFailed);
            }
            GUILayout.Space(12);
            if (_toBuild != null && GUILayout.Button(Loc.T("Открывать на стройке"), _button, GUILayout.Height(76)))
            {
                // After the run summary is a natural break: the store may show a fullscreen ad.
                Sdk.Interstitial();
                _toBuild();
            }
            GUILayout.Space(12);
            if (Game.CanWatchAdForTickets(State))
            {
                if (GUILayout.Button(Loc.F("+{0} билета · реклама", Game.Rules.AdTickets), _button2, GUILayout.Height(76))) WatchAdForTickets();
            }
            else if (GUILayout.Button(Loc.F("Новый забег (билетов: {0})", State.Tickets), _button2, GUILayout.Height(76)))
            {
                Sdk.Interstitial();
                StartRun(fromWindow: true);
            }
        }

        /// <summary>Brooms and hammers for a rewarded ad; they come once the ad was watched (at once in the editor).</summary>
        private void WatchAdForTools()
        {
            if (!Game.CanWatchAdForTools(State)) return;
            Sdk.Rewarded(() =>
            {
                if (!Game.AdTools(State)) return;
                _s.Save();
                _mode = Mode.Play;
                Toast(Loc.F("+{0} метлы и +{1} молотка за рекламу", Game.Rules.AdTools, Game.Rules.AdTools));
            }, AdFailed);
        }

        /// <summary>Tickets for a rewarded ad; they come once the ad was watched (at once in the editor).</summary>
        private void WatchAdForTickets()
        {
            if (!Game.CanWatchAdForTickets(State)) return;
            Sdk.Rewarded(() =>
            {
                if (!Game.AdTickets(State)) return;
                _s.Save();
                // From the «Билеты кончились» window straight into a run; after a run the button becomes «Новый забег».
                if (_mode == Mode.NoTickets) StartRun(fromWindow: true);
                Toast(Loc.F("+{0} билета за рекламу. Билетов: {1}", Game.Rules.AdTickets, State.Tickets));
            }, AdFailed);
        }

        private void AdFailed() => Toast(BuildScreen.AdFailed);
    }
}
