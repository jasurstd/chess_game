using System;
using System.Collections.Generic;

namespace SimpleChess
{
    /// <summary>
    /// Simple but decent engine: negamax + alpha-beta, MVV-LVA move ordering,
    /// capture quiescence search, material + piece-position evaluation.
    /// Pure C# so it can run on a background thread.
    /// </summary>
    public static class ChessAI
    {
        const int INF = 1000000;
        const int MATE = 100000;

        static readonly int[] Val = { 0, 100, 320, 330, 500, 900, 0 };
        static readonly int[] Attacker = { 0, 1, 3, 3, 5, 9, 2 };
        static readonly Random rng = new Random();

        /// <summary>Returns the best move (from = -1 when there are no legal moves).</summary>
        public static Move Search(Board b, int depth)
        {
            var moves = b.LegalMoves();
            if (moves.Count == 0) return new Move(-1, -1);
            Order(b, moves);

            bool exact = depth <= 1;                 // easy mode: full-window scores so we can pick "decent" moves
            int margin = exact ? 70 : 0;
            int best = -INF;
            var scores = new int[moves.Count];

            for (int i = 0; i < moves.Count; i++)
            {
                b.Make(moves[i]);
                int beta = exact ? INF : -(best - 1);
                int sc = -Negamax(b, depth - 1, -INF, beta, 1);
                b.Unmake();
                scores[i] = sc;
                if (sc > best) best = sc;
            }

            var cands = new List<Move>();
            for (int i = 0; i < moves.Count; i++)
                if (scores[i] >= best - margin) cands.Add(moves[i]);
            return cands[rng.Next(cands.Count)];
        }

        static int Negamax(Board b, int depth, int alpha, int beta, int ply)
        {
            if (b.halfmove >= 100) return 0;
            var moves = b.LegalMoves();
            if (moves.Count == 0) return b.InCheck(b.whiteToMove) ? -MATE + ply : 0;
            if (depth <= 0) return Quiesce(b, alpha, beta, 0, moves);

            Order(b, moves);
            for (int i = 0; i < moves.Count; i++)
            {
                b.Make(moves[i]);
                int sc = -Negamax(b, depth - 1, -beta, -alpha, ply + 1);
                b.Unmake();
                if (sc >= beta) return sc;
                if (sc > alpha) alpha = sc;
            }
            return alpha;
        }

        static int Quiesce(Board b, int alpha, int beta, int qd, List<Move> legal)
        {
            int stand = Eval(b);
            if (stand >= beta) return stand;
            if (stand > alpha) alpha = stand;
            if (qd >= 6) return alpha;

            var moves = legal ?? b.LegalMoves();
            var tactical = new List<Move>();
            foreach (var m in moves)
                if (b.sq[m.to] != 0 || m.isEP || m.promo != 0) tactical.Add(m);
            Order(b, tactical);

            for (int i = 0; i < tactical.Count; i++)
            {
                b.Make(tactical[i]);
                int sc = -Quiesce(b, -beta, -alpha, qd + 1, null);
                b.Unmake();
                if (sc >= beta) return sc;
                if (sc > alpha) alpha = sc;
            }
            return alpha;
        }

        static void Order(Board b, List<Move> moves)
        {
            int n = moves.Count;
            if (n < 2) return;
            var keys = new int[n];
            var arr = moves.ToArray();
            for (int i = 0; i < n; i++)
            {
                var m = arr[i];
                int victim = m.isEP ? PT.Pawn : Math.Abs(b.sq[m.to]);
                int att = Math.Abs(b.sq[m.from]);
                int s = 0;
                if (victim != 0) s += 10 * Val[victim] - Attacker[att];
                if (m.promo != 0) s += 10 * Val[m.promo];
                if (m.isCastle) s += 5;
                keys[i] = s;
            }
            Array.Sort(keys, arr);              // ascending
            for (int i = 0; i < n; i++) moves[i] = arr[n - 1 - i];
        }

        /// <summary>Static evaluation from the side-to-move's point of view (centipawns).</summary>
        static int Eval(Board b)
        {
            int nonPawn = 0;
            for (int s = 0; s < 64; s++)
            {
                int t = Math.Abs(b.sq[s]);
                if (t > PT.Pawn && t < PT.King) nonPawn += Val[t];
            }
            bool endgame = nonPawn < 2600;

            int score = 0;
            for (int s = 0; s < 64; s++)
            {
                int p = b.sq[s];
                if (p == 0) continue;
                int t = Math.Abs(p), sign = p > 0 ? 1 : -1;
                int f = s & 7, r = s >> 3;
                int rr = p > 0 ? r : 7 - r;                          // rank from the owner's perspective
                int centre = 14 - (Math.Abs(2 * f - 7) + Math.Abs(2 * r - 7)); // 0..12
                int v = Val[t];
                switch (t)
                {
                    case PT.Pawn:
                        v += rr * 6 + ((f == 3 || f == 4) ? rr * 3 : 0);
                        if (rr == 6) v += 30;
                        break;
                    case PT.Knight: v += centre * 5; if (rr == 0) v -= 12; break;
                    case PT.Bishop: v += centre * 3; if (rr == 0) v -= 8; break;
                    case PT.Rook: if (rr == 6) v += 15; break;
                    case PT.Queen: v += centre; break;
                    case PT.King:
                        if (endgame) v += centre * 6;
                        else v += rr == 0 ? 12 + ((f >= 5 || f <= 2) ? 10 : 0) : -rr * 10;
                        break;
                }
                score += sign * v;
            }
            return b.whiteToMove ? score : -score;
        }
    }
}
