using System.Collections.Generic;
using UnityEngine;

namespace SimpleChess
{
    /// <summary>
    /// Draws every sprite at runtime (piece silhouettes, board square, move markers),
    /// so the project needs no imported art. Replace Piece() with your own sprites if you like.
    /// </summary>
    public static class SpriteFactory
    {
        const int R = 192;                    // piece texture resolution
        const float DESIGN = 128f;            // shapes below are designed on a 128x128 canvas

        static readonly Dictionary<int, Sprite> pieceCache = new Dictionary<int, Sprite>();
        static Sprite square, dot, ring;

        // ------------------------------------------------------------ simple sprites

        public static Sprite Square()
        {
            if (square != null) return square;
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color[16];
            for (int i = 0; i < 16; i++) px[i] = Color.white;
            tex.SetPixels(px); tex.filterMode = FilterMode.Point; tex.Apply();
            square = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            return square;
        }

        public static Sprite Dot() { if (dot == null) dot = Disc(10f, 0f); return dot; }
        public static Sprite Ring() { if (ring == null) ring = Disc(30f, 24f); return ring; }

        // filled disc (inner = 0) or ring on a 64px texture that spans exactly one world unit
        static Sprite Disc(float outer, float inner)
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true);
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(S / 2f, S / 2f));
                    float a = Mathf.Clamp01(outer - d + 0.5f);
                    if (inner > 0f) a *= Mathf.Clamp01(d - inner + 0.5f);
                    px[y * S + x] = new Color(1, 1, 1, a);
                }
            tex.SetPixels(px); tex.filterMode = FilterMode.Bilinear; tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
        }

        // ------------------------------------------------------------ piece sprites

        public static Sprite Piece(int type, bool white)
        {
            int key = type * 2 + (white ? 1 : 0);
            Sprite s;
            if (pieceCache.TryGetValue(key, out s)) return s;
            s = BuildPiece(type, white);
            pieceCache[key] = s;
            return s;
        }

        delegate bool Fn(float x, float y);
        struct Sh { public Fn f; public bool cut; }

        static Sh Add(Fn f) { return new Sh { f = f, cut = false }; }
        static Sh Cut(Fn f) { return new Sh { f = f, cut = true }; }
        static Fn Rect_(float x0, float y0, float x1, float y1) { return (x, y) => x >= x0 && x <= x1 && y >= y0 && y <= y1; }
        static Fn Circ(float cx, float cy, float r) { return (x, y) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r; }
        static Fn Ell(float cx, float cy, float rx, float ry)
        {
            return (x, y) => ((x - cx) * (x - cx)) / (rx * rx) + ((y - cy) * (y - cy)) / (ry * ry) <= 1f;
        }
        static Fn Poly(params float[] p)
        {
            return (x, y) =>
            {
                bool inside = false;
                int n = p.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    float xi = p[2 * i], yi = p[2 * i + 1], xj = p[2 * j], yj = p[2 * j + 1];
                    if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi)) inside = !inside;
                }
                return inside;
            };
        }

        static List<Sh> Shapes(int type)
        {
            var l = new List<Sh>();
            // common foot
            l.Add(Add(Rect_(28, 12, 100, 24)));
            l.Add(Add(Rect_(36, 22, 92, 34)));

            switch (type)
            {
                case PT.Pawn:
                    l.Add(Add(Poly(52, 74, 76, 74, 86, 34, 42, 34)));
                    l.Add(Add(Rect_(46, 68, 82, 78)));
                    l.Add(Add(Circ(64, 90, 15)));
                    break;
                case PT.Rook:
                    l.Add(Add(Rect_(44, 30, 84, 84)));
                    l.Add(Add(Rect_(40, 28, 88, 38)));
                    l.Add(Add(Rect_(36, 84, 92, 104)));
                    l.Add(Cut(Rect_(48, 96, 58, 106)));
                    l.Add(Cut(Rect_(70, 96, 80, 106)));
                    break;
                case PT.Knight:
                    l.Add(Add(Poly(38, 30, 92, 30, 92, 60, 88, 86, 74, 104, 66, 116, 58, 106,
                                   48, 106, 30, 78, 27, 68, 34, 62, 48, 70, 60, 60, 50, 44)));
                    l.Add(Cut(Circ(54, 92, 3.4f)));
                    break;
                case PT.Bishop:
                    l.Add(Add(Poly(52, 60, 76, 60, 88, 32, 40, 32)));
                    l.Add(Add(Rect_(46, 56, 82, 64)));
                    l.Add(Add(Ell(64, 82, 16, 24)));
                    l.Add(Add(Circ(64, 109, 6)));
                    l.Add(Cut(Poly(66, 84, 72, 92, 75, 90, 69, 82)));
                    break;
                case PT.Queen:
                    l.Add(Add(Poly(50, 70, 78, 70, 90, 32, 38, 32)));
                    l.Add(Add(Rect_(46, 64, 82, 74)));
                    l.Add(Add(Poly(38, 70, 30, 106, 48, 88, 56, 110, 64, 90, 72, 110, 80, 88, 98, 106, 90, 70)));
                    l.Add(Add(Circ(30, 108, 5)));
                    l.Add(Add(Circ(56, 113, 5)));
                    l.Add(Add(Circ(72, 113, 5)));
                    l.Add(Add(Circ(98, 108, 5)));
                    break;
                case PT.King:
                    l.Add(Add(Poly(48, 78, 80, 78, 90, 32, 38, 32)));
                    l.Add(Add(Rect_(44, 76, 84, 90)));
                    l.Add(Add(Rect_(60, 90, 68, 118)));
                    l.Add(Add(Rect_(52, 101, 76, 109)));
                    break;
            }
            return l;
        }

        static Sprite BuildPiece(int type, bool white)
        {
            var shapes = Shapes(type);
            var mask = new bool[R * R];
            float sc = DESIGN / R;

            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    float wx = (x + 0.5f) * sc, wy = (y + 0.5f) * sc;
                    bool v = false;
                    for (int i = 0; i < shapes.Count; i++)
                        if (shapes[i].f(wx, wy)) v = !shapes[i].cut;
                    mask[y * R + x] = v;
                }

            var grown = Dilate(mask, 4);                       // mask + 4px => outline band
            var inv = new bool[R * R];
            for (int i = 0; i < inv.Length; i++) inv[i] = !mask[i];
            var nearEdge = Dilate(inv, 4);                     // inside pixels close to the outside => bevel

            Color32 fill = white ? new Color(0.98f, 0.96f, 0.90f) : new Color(0.20f, 0.20f, 0.23f);
            Color32 bevel = white ? new Color(0.76f, 0.72f, 0.63f) : new Color(0.44f, 0.44f, 0.50f);
            Color32 outline = new Color(0.04f, 0.04f, 0.05f);
            Color32 clear = new Color32(0, 0, 0, 0);

            var px = new Color32[R * R];
            for (int i = 0; i < px.Length; i++)
                px[i] = mask[i] ? (nearEdge[i] ? bevel : fill) : (grown[i] ? outline : clear);

            var tex = new Texture2D(R, R, TextureFormat.RGBA32, true);
            tex.SetPixels32(px);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply(true);
            return Sprite.Create(tex, new Rect(0, 0, R, R), new Vector2(0.5f, 0.5f), R);
        }

        // separable box dilation: result[i] is true if any src pixel within r (square window) is true
        static bool[] Dilate(bool[] src, int r)
        {
            var tmp = new bool[R * R];
            var dst = new bool[R * R];
            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    bool v = false;
                    int a = Mathf.Max(0, x - r), b = Mathf.Min(R - 1, x + r);
                    for (int k = a; k <= b && !v; k++) v = src[y * R + k];
                    tmp[y * R + x] = v;
                }
            for (int y = 0; y < R; y++)
                for (int x = 0; x < R; x++)
                {
                    bool v = false;
                    int a = Mathf.Max(0, y - r), b = Mathf.Min(R - 1, y + r);
                    for (int k = a; k <= b && !v; k++) v = tmp[k * R + x];
                    dst[y * R + x] = v;
                }
            return dst;
        }
    }
}
