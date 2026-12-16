using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SimpleChess
{
    /// <summary>
    /// Complete 2D chess game. Drop this folder into Assets/ and press Play in ANY scene -
    /// the game creates its own camera, board, pieces and UI automatically.
    /// </summary>
    [DisallowMultipleComponent]
    public class ChessGame : MonoBehaviour
    {
        public static ChessGame instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (instance == null) new GameObject("ChessGame").AddComponent<ChessGame>();
        }

        [Header("Look")]
        public Color lightColor = new Color(0.93f, 0.85f, 0.70f);
        public Color darkColor = new Color(0.70f, 0.53f, 0.39f);
        public Color backgroundColor = new Color(0.16f, 0.16f, 0.18f);
        public Color lastMoveColor = new Color(1.00f, 0.92f, 0.20f, 0.45f);
        public Color selectedColor = new Color(0.25f, 0.80f, 0.35f, 0.55f);
        public Color checkColor = new Color(0.95f, 0.15f, 0.15f, 0.65f);
        public float moveAnimSeconds = 0.15f;

        [Header("Game")]
        public bool vsComputer = true;
        public bool playAsWhite = true;
        [Range(1, 5)] public int difficulty = 3;

        // ---- game state
        Board board = new Board();
        List<Move> legal = new List<Move>();
        readonly List<Move> played = new List<Move>();
        readonly List<string> sans = new List<string>();
        readonly List<string> keys = new List<string>();
        bool gameOver;
        string status = "";
        bool flipped;

        // ---- interaction
        int selected = -1;
        bool dragging;
        List<Move> pendingPromo;
        int promoChoice = -1;         // set by GUI, consumed in Update
        bool promoCancel;
        enum Todo { None, NewGame, Undo }
        Todo todo = Todo.None;
        Task<Move> aiTask;

        // ---- view
        Camera cam;
        Transform piecesRoot;
        readonly Transform[] sqT = new Transform[64];
        readonly SpriteRenderer[] hl = new SpriteRenderer[64];
        readonly SpriteRenderer[] mark = new SpriteRenderer[64];
        readonly GameObject[] pieceGO = new GameObject[64];
        GameObject animGO;
        Vector3 animFrom, animTo;
        float animT = 1f;

        // ---- GUI
        const float PanelW = 230f;
        Vector2 scroll;
        int lastSanCount;
        bool stylesReady;
        GUIStyle coordStyle, bigStyle, statusStyle;
        static readonly string[] LevelNames = { "Beginner", "Easy", "Medium", "Hard", "Expert" };

        float UI { get { return Mathf.Clamp(Screen.height / 720f, 1f, 3f); } }

        // =================================================================== lifecycle

        void Awake() { instance = this; }

        void Start()
        {
            SetupCamera();
            BuildBoard();
            NewGame();
        }

        void SetupCamera()
        {
            cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera");
                go.tag = "MainCamera";
                cam = go.AddComponent<Camera>();
            }
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = backgroundColor;
            cam.transform.position = new Vector3(3.5f, 3.5f, -10f);
            cam.transform.rotation = Quaternion.identity;
        }

        void LateUpdate()
        {
            if (cam == null) return;
            // fit the 8x8 board into the area left of the side panel
            float panelPx = (PanelW + 16f) * UI;
            float availW = Mathf.Max(100f, Screen.width - panelPx);
            float ppu = Mathf.Min(availW / 9.4f, Screen.height / 9.4f);
            cam.orthographicSize = Screen.height / (2f * ppu);
            cam.transform.position = new Vector3(3.5f + (panelPx * 0.5f) / ppu, 3.5f, -10f);
        }

        void BuildBoard()
        {
            var root = new GameObject("Board").transform;
            root.SetParent(transform, false);
            piecesRoot = new GameObject("Pieces").transform;
            piecesRoot.SetParent(transform, false);

            for (int s = 0; s < 64; s++)
            {
                int f = s & 7, r = s >> 3;
                var go = new GameObject("Square " + SqName(s));
                go.transform.SetParent(root, false);
                sqT[s] = go.transform;
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = SpriteFactory.Square();
                sr.color = ((f + r) & 1) == 0 ? darkColor : lightColor;
                sr.sortingOrder = 0;

                var h = new GameObject("Highlight");
                h.transform.SetParent(go.transform, false);
                hl[s] = h.AddComponent<SpriteRenderer>();
                hl[s].sprite = SpriteFactory.Square();
                hl[s].color = Color.clear;
                hl[s].sortingOrder = 1;

                var m = new GameObject("Mark");
                m.transform.SetParent(go.transform, false);
                mark[s] = m.AddComponent<SpriteRenderer>();
                mark[s].sprite = SpriteFactory.Dot();
                mark[s].color = new Color(0f, 0f, 0f, 0.28f);
                mark[s].sortingOrder = 2;
                mark[s].enabled = false;
            }
        }

        void PlaceBoard()
        {
            for (int s = 0; s < 64; s++) sqT[s].position = SqToWorld(s);
        }

        // =================================================================== helpers

        static string SqName(int s) { return "" + (char)('a' + (s & 7)) + (char)('1' + (s >> 3)); }

        Vector3 FRToWorld(int f, int r)
        {
            return flipped ? new Vector3(7 - f, 7 - r, 0) : new Vector3(f, r, 0);
        }
        Vector3 SqToWorld(int s) { return FRToWorld(s & 7, s >> 3); }

        Vector3 ScreenToWorld(Vector2 mp)
        {
            var w = cam.ScreenToWorldPoint(new Vector3(mp.x, mp.y, -cam.transform.position.z));
            w.z = 0;
            return w;
        }

        int ScreenToSquare(Vector2 mp)
        {
            var w = ScreenToWorld(mp);
            int x = Mathf.FloorToInt(w.x + 0.5f), y = Mathf.FloorToInt(w.y + 0.5f);
            if (x < 0 || x > 7 || y < 0 || y > 7) return -1;
            int f = flipped ? 7 - x : x, r = flipped ? 7 - y : y;
            return r * 8 + f;
        }

        bool OverPanel(Vector2 mp) { return mp.x / UI > Screen.width / UI - PanelW - 12f; }

        bool IsAITurn() { return vsComputer && board.whiteToMove != playAsWhite; }

        bool HasMove(int from, int to)
        {
            for (int i = 0; i < legal.Count; i++) if (legal[i].from == from && legal[i].to == to) return true;
            return false;
        }

        // ---- input abstraction (works with the old Input Manager and the new Input System)
        static Vector2 MousePosition()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
            return Input.mousePosition;
#endif
        }
        static bool MouseDown()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }
        static bool MouseUp()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.wasReleasedThisFrame;
#else
            return Input.GetMouseButtonUp(0);
#endif
        }
        static bool MouseHeld()
        {
#if ENABLE_INPUT_SYSTEM
            return Mouse.current != null && Mouse.current.leftButton.isPressed;
#else
            return Input.GetMouseButton(0);
#endif
        }

        // =================================================================== game flow

        void NewGame()
        {
            aiTask = null;
            board.Reset();
            played.Clear(); sans.Clear(); keys.Clear();
            keys.Add(board.Key());
            selected = -1; dragging = false; pendingPromo = null;
            flipped = vsComputer && !playAsWhite;
            PlaceBoard();
            UpdateStatus();
            RefreshView();
        }

        void UndoMove()
        {
            if (played.Count == 0) return;
            aiTask = null;                      // cancel any pending computer move
            UndoOne();
            if (vsComputer && IsAITurn() && played.Count > 0) UndoOne();
            selected = -1; dragging = false; pendingPromo = null;
            UpdateStatus();
            RefreshView();
        }

        void UndoOne()
        {
            board.Unmake();
            played.RemoveAt(played.Count - 1);
            sans.RemoveAt(sans.Count - 1);
            keys.RemoveAt(keys.Count - 1);
        }

        void UpdateStatus()
        {
            legal = board.LegalMoves();
            bool check = board.InCheck(board.whiteToMove);
            string side = board.whiteToMove ? "White" : "Black";
            gameOver = true;

            if (legal.Count == 0)
                status = check ? "Checkmate! " + (board.whiteToMove ? "Black" : "White") + " wins" : "Stalemate - draw";
            else if (board.InsufficientMaterial())
                status = "Draw - insufficient material";
            else if (CountRepetitions() >= 3)
                status = "Draw - threefold repetition";
            else if (board.halfmove >= 100)
                status = "Draw - 50-move rule";
            else
            {
                gameOver = false;
                status = side + " to move" + (check ? " - CHECK" : "");
            }
        }

        int CountRepetitions()
        {
            string k = keys[keys.Count - 1];
            int n = 0;
            for (int i = 0; i < keys.Count; i++) if (keys[i] == k) n++;
            return n;
        }

        void TryMove(int from, int to, bool animate)
        {
            var matches = new List<Move>();
            foreach (var m in legal) if (m.from == from && m.to == to) matches.Add(m);
            if (matches.Count == 0) return;
            if (matches[0].promo != 0)
            {
                pendingPromo = matches;        // ask the player what to promote to
                dragging = false;
                RefreshView();
                return;
            }
            DoMove(matches[0], animate);
        }

        void DoMove(Move m, bool animate)
        {
            string san = ToSan(m);
            board.Make(m);
            played.Add(m);
            keys.Add(board.Key());
            selected = -1; dragging = false; pendingPromo = null;
            UpdateStatus();
            if (legal.Count == 0 && board.InCheck(board.whiteToMove)) san += "#";
            else if (board.InCheck(board.whiteToMove)) san += "+";
            sans.Add(san);
            RefreshView();

            if (animate && pieceGO[m.to] != null && moveAnimSeconds > 0f)
            {
                animGO = pieceGO[m.to];
                animFrom = SqToWorld(m.from);
                animTo = SqToWorld(m.to);
                animT = 0f;
                animGO.transform.position = animFrom;
                animGO.GetComponent<SpriteRenderer>().sortingOrder = 20;
            }
        }

        string ToSan(Move m)
        {
            if (m.isCastle) return m.to > m.from ? "O-O" : "O-O-O";
            int type = System.Math.Abs(board.sq[m.from]);
            bool capture = board.sq[m.to] != 0 || m.isEP;
            var sb = new StringBuilder();
            if (type == PT.Pawn)
            {
                if (capture) sb.Append((char)('a' + (m.from & 7))).Append('x');
                sb.Append(SqName(m.to));
                if (m.promo != 0) sb.Append('=').Append(PieceLetter(m.promo));
                return sb.ToString();
            }
            sb.Append(PieceLetter(type));
            bool ambiguous = false, sameFile = false, sameRank = false;
            foreach (var o in legal)
            {
                if (o.from == m.from || o.to != m.to || System.Math.Abs(board.sq[o.from]) != type) continue;
                ambiguous = true;
                if ((o.from & 7) == (m.from & 7)) sameFile = true;
                if ((o.from >> 3) == (m.from >> 3)) sameRank = true;
            }
            if (ambiguous)
            {
                if (!sameFile) sb.Append((char)('a' + (m.from & 7)));
                else if (!sameRank) sb.Append((char)('1' + (m.from >> 3)));
                else sb.Append(SqName(m.from));
            }
            if (capture) sb.Append('x');
            sb.Append(SqName(m.to));
            return sb.ToString();
        }

        static char PieceLetter(int t)
        {
            switch (t) { case PT.Knight: return 'N'; case PT.Bishop: return 'B'; case PT.Rook: return 'R'; case PT.Queen: return 'Q'; default: return 'K'; }
        }

        // =================================================================== view

        void RefreshView()
        {
            animGO = null;
            for (int s = 0; s < 64; s++)
            {
                if (pieceGO[s] != null) Destroy(pieceGO[s]);
                pieceGO[s] = null;
            }
            for (int s = 0; s < 64; s++)
            {
                int p = board.sq[s];
                if (p == 0) continue;
                var go = new GameObject("Piece " + SqName(s));
                go.transform.SetParent(piecesRoot, false);
                go.transform.position = SqToWorld(s);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = SpriteFactory.Piece(System.Math.Abs(p), p > 0);
                sr.sortingOrder = 3;
                pieceGO[s] = go;
            }

            for (int s = 0; s < 64; s++) { hl[s].color = Color.clear; mark[s].enabled = false; }
            if (played.Count > 0)
            {
                var lm = played[played.Count - 1];
                hl[lm.from].color = lastMoveColor;
                hl[lm.to].color = lastMoveColor;
            }
            if (selected >= 0)
            {
                hl[selected].color = selectedColor;
                foreach (var m in legal)
                {
                    if (m.from != selected) continue;
                    bool cap = board.sq[m.to] != 0 || m.isEP;
                    mark[m.to].sprite = cap ? SpriteFactory.Ring() : SpriteFactory.Dot();
                    mark[m.to].enabled = true;
                }
            }
            if (board.InCheck(board.whiteToMove))
            {
                int k = board.KingSquare(board.whiteToMove);
                if (k >= 0) hl[k].color = checkColor;
            }
        }

        // =================================================================== update loop

        void Update()
        {
            // deferred GUI actions (never mutate state in the middle of IMGUI layout)
            if (todo == Todo.NewGame) { todo = Todo.None; NewGame(); }
            else if (todo == Todo.Undo) { todo = Todo.None; UndoMove(); }

            if (promoCancel) { promoCancel = false; pendingPromo = null; selected = -1; RefreshView(); }
            if (promoChoice >= 0)
            {
                int choice = promoChoice; promoChoice = -1;
                if (pendingPromo != null)
                    foreach (var m in pendingPromo) if (m.promo == choice) { DoMove(m, false); break; }
            }

            // move animation
            if (animGO != null)
            {
                animT += Time.deltaTime / Mathf.Max(0.01f, moveAnimSeconds);
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(animT));
                animGO.transform.position = Vector3.Lerp(animFrom, animTo, t);
                if (animT >= 1f)
                {
                    animGO.GetComponent<SpriteRenderer>().sortingOrder = 3;
                    animGO = null;
                }
            }

            // computer move
            if (aiTask != null && aiTask.IsCompleted)
            {
                var t = aiTask; aiTask = null;
                if (t.IsFaulted) { Debug.LogException(t.Exception); vsComputer = false; }
                else if (!gameOver && IsAITurn() && t.Result.from >= 0) DoMove(t.Result, true);
            }
            if (!gameOver && IsAITurn() && aiTask == null && animGO == null)
            {
                var clone = board.Clone();
                int depth = difficulty;
                aiTask = Task.Run(() => ChessAI.Search(clone, depth));
            }

            // human input
            if (gameOver || aiTask != null || pendingPromo != null || IsAITurn()) { dragging = false; return; }

            Vector2 mp = MousePosition();
            if (MouseDown() && !OverPanel(mp)) HandlePress(ScreenToSquare(mp));

            if (dragging)
            {
                if (selected >= 0 && pieceGO[selected] != null && MouseHeld())
                {
                    var w = ScreenToWorld(mp);
                    pieceGO[selected].transform.position = w;
                    pieceGO[selected].GetComponent<SpriteRenderer>().sortingOrder = 20;
                }
                if (MouseUp())
                {
                    dragging = false;
                    int s = ScreenToSquare(mp);
                    if (selected >= 0 && s >= 0 && s != selected && HasMove(selected, s)) TryMove(selected, s, false);
                    else RefreshView();          // snap the piece back
                }
            }
        }

        void HandlePress(int s)
        {
            if (s < 0) { selected = -1; RefreshView(); return; }
            if (selected >= 0 && HasMove(selected, s)) { TryMove(selected, s, true); return; }
            int p = board.sq[s];
            bool own = p != 0 && (p > 0) == board.whiteToMove;
            if (own) { selected = s; dragging = true; }
            else selected = -1;
            RefreshView();
        }

        // =================================================================== GUI

        void EnsureStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            GUI.skin.label.fontSize = 14;
            GUI.skin.button.fontSize = 14;
            GUI.skin.box.fontSize = 16;
            coordStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
            coordStyle.normal.textColor = new Color(0.75f, 0.75f, 0.75f);
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            bigStyle.normal.textColor = Color.white;
            statusStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, wordWrap = true };
        }

        void OnGUI()
        {
            if (cam == null) return;
            EnsureStyles();
            float ui = UI;
            GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
            float gw = Screen.width / ui, gh = Screen.height / ui;

            DrawCoords(ui);

            // ---------------- side panel
            var panel = new Rect(gw - PanelW - 8f, 8f, PanelW, gh - 16f);
            GUI.Box(panel, GUIContent.none);
            GUILayout.BeginArea(new Rect(panel.x + 10f, panel.y + 10f, panel.width - 20f, panel.height - 20f));

            GUILayout.Label("2D CHESS", bigStyle);
            string st = aiTask != null ? "Computer is thinking..." : status;
            GUILayout.Label(st, statusStyle);
            GUILayout.Space(6f);

            int mode = GUILayout.Toolbar(vsComputer ? 1 : 0, new[] { "2 Players", "vs Computer" });
            if ((mode == 1) != vsComputer) { vsComputer = mode == 1; todo = Todo.NewGame; }

            if (vsComputer)
            {
                GUILayout.Space(4f);
                GUILayout.Label("Play as");
                int c = GUILayout.Toolbar(playAsWhite ? 0 : 1, new[] { "White", "Black" });
                if ((c == 0) != playAsWhite) { playAsWhite = c == 0; todo = Todo.NewGame; }
                GUILayout.Label("Level: " + LevelNames[Mathf.Clamp(difficulty, 1, 5) - 1]);
                difficulty = Mathf.RoundToInt(GUILayout.HorizontalSlider(difficulty, 1, 5));
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("New Game", GUILayout.Height(30f))) todo = Todo.NewGame;
            if (GUILayout.Button("Undo", GUILayout.Height(30f))) todo = Todo.Undo;
            if (GUILayout.Button("Flip Board", GUILayout.Height(30f))) { flipped = !flipped; PlaceBoard(); RefreshView(); }

            GUILayout.Space(8f);
            GUILayout.Label("Moves");
            if (sans.Count != lastSanCount) { lastSanCount = sans.Count; scroll.y = float.MaxValue; }
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
            for (int i = 0; i < sans.Count; i += 2)
            {
                string line = (i / 2 + 1) + ".  " + sans[i] + (i + 1 < sans.Count ? "     " + sans[i + 1] : "");
                GUILayout.Label(line);
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            float boardCx = (gw - PanelW - 16f) * 0.5f;

            // ---------------- promotion dialog
            if (pendingPromo != null)
            {
                var r = new Rect(boardCx - 190f, gh * 0.5f - 60f, 380f, 120f);
                GUI.Box(r, GUIContent.none);
                GUI.Box(r, "Promote pawn to:");
                GUILayout.BeginArea(new Rect(r.x + 10f, r.y + 36f, r.width - 20f, r.height - 44f));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Queen", GUILayout.Height(60f))) promoChoice = PT.Queen;
                if (GUILayout.Button("Rook", GUILayout.Height(60f))) promoChoice = PT.Rook;
                if (GUILayout.Button("Bishop", GUILayout.Height(60f))) promoChoice = PT.Bishop;
                if (GUILayout.Button("Knight", GUILayout.Height(60f))) promoChoice = PT.Knight;
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
                if (GUI.Button(new Rect(r.xMax - 26f, r.y + 4f, 22f, 22f), "x")) promoCancel = true;
            }

            // ---------------- game-over banner
            if (gameOver)
            {
                var r = new Rect(boardCx - 220f, gh * 0.5f - 50f, 440f, 100f);
                GUI.Box(r, GUIContent.none);
                GUI.Box(r, GUIContent.none);
                GUI.Label(r, status, bigStyle);
            }
        }

        void DrawCoords(float ui)
        {
            for (int i = 0; i < 8; i++)
            {
                var a = cam.WorldToScreenPoint(new Vector3(FRToWorld(i, 0).x, -0.62f, 0f));
                GUI.Label(new Rect(a.x / ui - 12f, (Screen.height - a.y) / ui - 12f, 24f, 24f), ((char)('a' + i)).ToString(), coordStyle);
                var b = cam.WorldToScreenPoint(new Vector3(-0.62f, FRToWorld(0, i).y, 0f));
                GUI.Label(new Rect(b.x / ui - 12f, (Screen.height - b.y) / ui - 12f, 24f, 24f), ((char)('1' + i)).ToString(), coordStyle);
            }
        }
    }
}
