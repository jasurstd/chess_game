using System;
using System.Collections.Generic;

namespace SimpleChess
{
    /// <summary>Piece types. Board stores +type for white, -type for black, 0 for empty.</summary>
    public static class PT
    {
        public const int None = 0, Pawn = 1, Knight = 2, Bishop = 3, Rook = 4, Queen = 5, King = 6;
    }

    public struct Move
    {
        public int from, to, promo;
        public bool isEP, isCastle;

        public Move(int from, int to, int promo = 0, bool isEP = false, bool isCastle = false)
        {
            this.from = from; this.to = to; this.promo = promo; this.isEP = isEP; this.isCastle = isCastle;
        }
    }

    /// <summary>
    /// Full chess rules: legal move generation, castling, en passant, promotion,
    /// check detection, 50-move counter, insufficient material.
    /// Square index = rank * 8 + file (a1 = 0, h1 = 7, a8 = 56, h8 = 63).
    /// </summary>
    public class Board
    {
        public int[] sq = new int[64];
        public bool whiteToMove = true;
        public int castling = 15;      // bit 1 = white O-O, 2 = white O-O-O, 4 = black O-O, 8 = black O-O-O
        public int ep = -1;            // en-passant target square or -1
        public int halfmove = 0;       // half-move clock for the 50-move rule
        public int fullmove = 1;

        struct Undo
        {
            public Move m;
            public int moved, captured, capSq, castling, ep, half, full;
        }
        readonly Stack<Undo> hist = new Stack<Undo>();

        static readonly int[] KnightDF = { 1, 2, 2, 1, -1, -2, -2, -1 };
        static readonly int[] KnightDR = { 2, 1, -1, -2, -2, -1, 1, 2 };
        static readonly int[] KingDF = { 1, 1, 1, 0, 0, -1, -1, -1 };
        static readonly int[] KingDR = { 1, 0, -1, 1, -1, 1, 0, -1 };
        // first four = orthogonal (rook), last four = diagonal (bishop)
        static readonly int[] DirF = { 1, -1, 0, 0, 1, 1, -1, -1 };
        static readonly int[] DirR = { 0, 0, 1, -1, 1, -1, 1, -1 };

        static readonly int[] CastleMask = BuildCastleMask();
        static int[] BuildCastleMask()
        {
            var m = new int[64];
            for (int i = 0; i < 64; i++) m[i] = 15;
            m[0] = 13; m[7] = 14; m[4] = 12;
            m[56] = 7; m[63] = 11; m[60] = 3;
            return m;
        }

        public Board() { Reset(); }

        public void Reset()
        {
            Array.Clear(sq, 0, 64);
            int[] back = { PT.Rook, PT.Knight, PT.Bishop, PT.Queen, PT.King, PT.Bishop, PT.Knight, PT.Rook };
            for (int f = 0; f < 8; f++)
            {
                sq[f] = back[f];
                sq[8 + f] = PT.Pawn;
                sq[48 + f] = -PT.Pawn;
                sq[56 + f] = -back[f];
            }
            whiteToMove = true; castling = 15; ep = -1; halfmove = 0; fullmove = 1;
            hist.Clear();
        }

        public Board Clone()
        {
            var c = new Board();
            Array.Copy(sq, c.sq, 64);
            c.whiteToMove = whiteToMove; c.castling = castling; c.ep = ep;
            c.halfmove = halfmove; c.fullmove = fullmove;
            return c;
        }

        public void LoadFen(string fen)
        {
            Array.Clear(sq, 0, 64);
            hist.Clear();
            var parts = fen.Split(' ');
            var ranks = parts[0].Split('/');
            for (int i = 0; i < 8; i++)
            {
                int r = 7 - i, f = 0;
                foreach (char c in ranks[i])
                {
                    if (char.IsDigit(c)) { f += c - '0'; continue; }
                    int t = 0;
                    switch (char.ToLower(c))
                    {
                        case 'p': t = PT.Pawn; break;
                        case 'n': t = PT.Knight; break;
                        case 'b': t = PT.Bishop; break;
                        case 'r': t = PT.Rook; break;
                        case 'q': t = PT.Queen; break;
                        case 'k': t = PT.King; break;
                    }
                    sq[r * 8 + f] = char.IsUpper(c) ? t : -t;
                    f++;
                }
            }
            whiteToMove = parts.Length < 2 || parts[1] == "w";
            castling = 0;
            if (parts.Length > 2)
            {
                if (parts[2].Contains("K")) castling |= 1;
                if (parts[2].Contains("Q")) castling |= 2;
                if (parts[2].Contains("k")) castling |= 4;
                if (parts[2].Contains("q")) castling |= 8;
            }
            ep = -1;
            if (parts.Length > 3 && parts[3] != "-") ep = (parts[3][1] - '1') * 8 + (parts[3][0] - 'a');
            halfmove = parts.Length > 4 ? int.Parse(parts[4]) : 0;
            fullmove = parts.Length > 5 ? int.Parse(parts[5]) : 1;
        }

        // ---------------------------------------------------------------- attacks / check

        public bool IsAttacked(int s, bool byWhite)
        {
            int f = s & 7, r = s >> 3, sign = byWhite ? 1 : -1;

            int pr = byWhite ? r - 1 : r + 1;
            if (pr >= 0 && pr < 8)
            {
                if (f > 0 && sq[pr * 8 + f - 1] == sign * PT.Pawn) return true;
                if (f < 7 && sq[pr * 8 + f + 1] == sign * PT.Pawn) return true;
            }
            for (int i = 0; i < 8; i++)
            {
                int nf = f + KnightDF[i], nr = r + KnightDR[i];
                if (nf < 0 || nf > 7 || nr < 0 || nr > 7) continue;
                if (sq[nr * 8 + nf] == sign * PT.Knight) return true;
                nf = f + KingDF[i]; nr = r + KingDR[i];
                if (nf < 0 || nf > 7 || nr < 0 || nr > 7) continue;
                if (sq[nr * 8 + nf] == sign * PT.King) return true;
            }
            for (int d = 0; d < 8; d++)
            {
                bool diag = d >= 4;
                int nf = f + DirF[d], nr = r + DirR[d];
                while (nf >= 0 && nf < 8 && nr >= 0 && nr < 8)
                {
                    int p = sq[nr * 8 + nf];
                    if (p != 0)
                    {
                        if (p == sign * PT.Queen || p == sign * (diag ? PT.Bishop : PT.Rook)) return true;
                        break;
                    }
                    nf += DirF[d]; nr += DirR[d];
                }
            }
            return false;
        }

        public int KingSquare(bool white)
        {
            int k = white ? PT.King : -PT.King;
            for (int i = 0; i < 64; i++) if (sq[i] == k) return i;
            return -1;
        }

        public bool InCheck(bool white)
        {
            int k = KingSquare(white);
            return k >= 0 && IsAttacked(k, !white);
        }

        // ---------------------------------------------------------------- move generation

        void AddPawn(List<Move> list, int from, int to, bool promo)
        {
            if (promo)
            {
                list.Add(new Move(from, to, PT.Queen));
                list.Add(new Move(from, to, PT.Rook));
                list.Add(new Move(from, to, PT.Bishop));
                list.Add(new Move(from, to, PT.Knight));
            }
            else list.Add(new Move(from, to));
        }

        void GenPseudo(List<Move> list)
        {
            int side = whiteToMove ? 1 : -1;
            for (int s = 0; s < 64; s++)
            {
                int p = sq[s];
                if (p * side <= 0) continue;
                int type = Math.Abs(p), f = s & 7, r = s >> 3;

                switch (type)
                {
                    case PT.Pawn:
                    {
                        int nr = r + side;
                        if (nr < 0 || nr > 7) break;
                        bool promo = nr == (whiteToMove ? 7 : 0);
                        if (sq[nr * 8 + f] == 0)
                        {
                            AddPawn(list, s, nr * 8 + f, promo);
                            if (r == (whiteToMove ? 1 : 6) && sq[(r + 2 * side) * 8 + f] == 0)
                                list.Add(new Move(s, (r + 2 * side) * 8 + f));
                        }
                        for (int df = -1; df <= 1; df += 2)
                        {
                            int nf = f + df;
                            if (nf < 0 || nf > 7) continue;
                            int t = nr * 8 + nf;
                            if (sq[t] * side < 0) AddPawn(list, s, t, promo);
                            else if (t == ep && sq[t] == 0) list.Add(new Move(s, t, 0, true));
                        }
                        break;
                    }
                    case PT.Knight:
                        for (int i = 0; i < 8; i++)
                        {
                            int nf = f + KnightDF[i], nr = r + KnightDR[i];
                            if (nf < 0 || nf > 7 || nr < 0 || nr > 7) continue;
                            int t = nr * 8 + nf;
                            if (sq[t] * side <= 0) list.Add(new Move(s, t));
                        }
                        break;
                    case PT.King:
                        for (int i = 0; i < 8; i++)
                        {
                            int nf = f + KingDF[i], nr = r + KingDR[i];
                            if (nf < 0 || nf > 7 || nr < 0 || nr > 7) continue;
                            int t = nr * 8 + nf;
                            if (sq[t] * side <= 0) list.Add(new Move(s, t));
                        }
                        if (whiteToMove && s == 4)
                        {
                            if ((castling & 1) != 0 && sq[5] == 0 && sq[6] == 0 && sq[7] == PT.Rook &&
                                !IsAttacked(4, false) && !IsAttacked(5, false) && !IsAttacked(6, false))
                                list.Add(new Move(4, 6, 0, false, true));
                            if ((castling & 2) != 0 && sq[1] == 0 && sq[2] == 0 && sq[3] == 0 && sq[0] == PT.Rook &&
                                !IsAttacked(4, false) && !IsAttacked(3, false) && !IsAttacked(2, false))
                                list.Add(new Move(4, 2, 0, false, true));
                        }
                        else if (!whiteToMove && s == 60)
                        {
                            if ((castling & 4) != 0 && sq[61] == 0 && sq[62] == 0 && sq[63] == -PT.Rook &&
                                !IsAttacked(60, true) && !IsAttacked(61, true) && !IsAttacked(62, true))
                                list.Add(new Move(60, 62, 0, false, true));
                            if ((castling & 8) != 0 && sq[57] == 0 && sq[58] == 0 && sq[59] == 0 && sq[56] == -PT.Rook &&
                                !IsAttacked(60, true) && !IsAttacked(59, true) && !IsAttacked(58, true))
                                list.Add(new Move(60, 58, 0, false, true));
                        }
                        break;
                    default: // bishop, rook, queen
                    {
                        int d0 = type == PT.Bishop ? 4 : 0;
                        int d1 = type == PT.Rook ? 4 : 8;
                        for (int d = d0; d < d1; d++)
                        {
                            int nf = f + DirF[d], nr = r + DirR[d];
                            while (nf >= 0 && nf < 8 && nr >= 0 && nr < 8)
                            {
                                int t = nr * 8 + nf;
                                int q = sq[t];
                                if (q * side > 0) break;
                                list.Add(new Move(s, t));
                                if (q != 0) break;
                                nf += DirF[d]; nr += DirR[d];
                            }
                        }
                        break;
                    }
                }
            }
        }

        public List<Move> LegalMoves()
        {
            var pseudo = new List<Move>(64);
            GenPseudo(pseudo);
            var res = new List<Move>(pseudo.Count);
            bool white = whiteToMove;
            for (int i = 0; i < pseudo.Count; i++)
            {
                Make(pseudo[i]);
                if (!InCheck(white)) res.Add(pseudo[i]);
                Unmake();
            }
            return res;
        }

        // ---------------------------------------------------------------- make / unmake

        public void Make(Move m)
        {
            int p = sq[m.from];
            int color = p > 0 ? 1 : -1;
            int type = Math.Abs(p);
            var u = new Undo
            {
                m = m, moved = p, captured = sq[m.to], capSq = m.to,
                castling = castling, ep = ep, half = halfmove, full = fullmove
            };
            if (m.isEP)
            {
                u.capSq = m.to - 8 * color;
                u.captured = sq[u.capSq];
                sq[u.capSq] = 0;
            }
            sq[m.to] = m.promo != 0 ? color * m.promo : p;
            sq[m.from] = 0;
            if (m.isCastle)
            {
                if (m.to > m.from) { sq[m.from + 1] = sq[m.from + 3]; sq[m.from + 3] = 0; }
                else { sq[m.from - 1] = sq[m.from - 4]; sq[m.from - 4] = 0; }
            }
            castling &= CastleMask[m.from] & CastleMask[m.to];
            ep = -1;
            if (type == PT.Pawn && Math.Abs(m.to - m.from) == 16) ep = (m.from + m.to) / 2;
            halfmove = (type == PT.Pawn || u.captured != 0) ? 0 : halfmove + 1;
            if (color < 0) fullmove++;
            whiteToMove = !whiteToMove;
            hist.Push(u);
        }

        public void Unmake()
        {
            var u = hist.Pop();
            var m = u.m;
            whiteToMove = !whiteToMove;
            sq[m.from] = u.moved;
            sq[m.to] = 0;
            if (u.captured != 0) sq[u.capSq] = u.captured;
            if (m.isCastle)
            {
                if (m.to > m.from) { sq[m.from + 3] = sq[m.from + 1]; sq[m.from + 1] = 0; }
                else { sq[m.from - 4] = sq[m.from - 1]; sq[m.from - 1] = 0; }
            }
            castling = u.castling; ep = u.ep; halfmove = u.half; fullmove = u.full;
        }

        // ---------------------------------------------------------------- draws

        /// <summary>Unique string for the position (used for threefold repetition).</summary>
        public string Key()
        {
            var c = new char[64];
            for (int i = 0; i < 64; i++) c[i] = (char)('a' + sq[i] + 6);
            return new string(c) + (whiteToMove ? 'w' : 'b') + castling + "," + ep;
        }

        public bool InsufficientMaterial()
        {
            int knights = 0, minors = 0, light = 0, dark = 0;
            for (int s = 0; s < 64; s++)
            {
                int t = Math.Abs(sq[s]);
                if (t == 0 || t == PT.King) continue;
                if (t == PT.Pawn || t == PT.Rook || t == PT.Queen) return false;
                minors++;
                if (t == PT.Knight) knights++;
                else if ((((s & 7) + (s >> 3)) & 1) == 0) dark++; else light++;
            }
            if (minors <= 1) return true;
            if (knights == 0 && (light == 0 || dark == 0)) return true; // only same-coloured bishops
            return false;
        }
    }
}
