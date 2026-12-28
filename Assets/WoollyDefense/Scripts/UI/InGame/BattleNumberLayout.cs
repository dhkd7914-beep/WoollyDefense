using System.Collections.Generic;
using UnityEngine;

namespace WoollyDefense.UI
{
    /// <summary>피해 숫자의 실제 폭, 튀어 오르는 크기, 화면 경계를 반영해 피격 지점 가까이 배치한다.</summary>
    public static class BattleNumberLayout
    {
        public const float TrackAnchor = 0.48f;

        // BuildTrack의 보스 배지와 일차 표식. 표시된 글자가 떠오르는 거리(최대 24)도 아래쪽에 비운다.
        public static Rect TrackBounds(Rect area) =>
            new Rect(area.xMax - 50f, area.yMin + area.height * TrackAnchor - 78f, 50f, 144f);

        public static Vector2 Place(Vector2 origin, Vector2 size, Rect area, List<Rect> occupied)
        {
            var half = size * 0.5f;
            var best = origin;
            float bestCost = float.MaxValue;
            // 평소에는 피격 지점 근처만 훑는다. 모서리가 가득 찬 경우에만 바깥쪽 빈칸도 찾는다.
            const float collision = 10000f;
            for (int lanes = 7; lanes <= 15 && bestCost >= collision; lanes += 8)
            {
                for (int row = 0; row < lanes; row++)
                {
                    float y = Mathf.Clamp(origin.y + Lane(row) * (size.y + 5f), area.yMin + half.y, area.yMax - half.y);
                    for (int col = 0; col < lanes; col++)
                    {
                        if (lanes > 7 && row < 7 && col < 7) continue;
                        float x = Mathf.Clamp(origin.x + Lane(col) * (size.x + 3f), area.xMin + half.x, area.xMax - half.x);
                        float cost = Mathf.Abs(x - origin.x) + Mathf.Abs(y - origin.y) * 1.45f;
                        if (cost >= bestCost) continue;
                        foreach (var box in occupied)
                        {
                            float w = Mathf.Min(x + half.x, box.xMax) - Mathf.Max(x - half.x, box.xMin);
                            if (w <= 0f) continue;
                            float h = Mathf.Min(y + half.y, box.yMax) - Mathf.Max(y - half.y, box.yMin);
                            if (h > 0f) cost += collision + w * h;
                            if (cost >= bestCost) break;
                        }
                        if (cost >= bestCost) continue;
                        best = new Vector2(x, y);
                        bestCost = cost;
                        if (cost == 0f) return best;
                    }
                }
            }
            return best;
        }

        static int Lane(int i) => (i % 2 == 0 ? -1 : 1) * ((i + 1) / 2);
    }
}
