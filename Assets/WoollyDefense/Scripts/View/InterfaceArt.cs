using System.Collections.Generic;
using UnityEngine;

namespace WoollyDefense.View
{
    /// <summary>로비와 전투에서 공유하는 그림. 각 조각의 범위와 9분할 여백은 Unity의 스프라이트 설정에 둔다.</summary>
    internal static class InterfaceArt
    {
        static readonly Dictionary<string, Sprite> Badges = new Dictionary<string, Sprite>();
        static readonly Dictionary<string, Sprite> EquipBadges = new Dictionary<string, Sprite>();
        static readonly Dictionary<string, Sprite> Boards = new Dictionary<string, Sprite>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Badges.Clear();
            EquipBadges.Clear();
            Boards.Clear();
        }

        static void Read(Dictionary<string, Sprite> target, string sheet)
        {
            foreach (var sprite in Resources.LoadAll<Sprite>("LobbyUI/" + sheet))
                target.Add(sprite.name, sprite);
        }

        public static Sprite Badge(string name)
        {
            if (name.StartsWith("_Atlas_Equip@", System.StringComparison.Ordinal))
            {
                if (EquipBadges.Count == 0)
                {
                    Read(EquipBadges, "EquipBadges");
                    Read(EquipBadges, "EquipExpansion");
                }
                EquipBadges.TryGetValue(name, out var equip);
                return equip;
            }
            if (Badges.Count == 0)
            {
                Read(Badges, "LobbyBadges");
                Read(Badges, "FieldBadges");
            }
            Badges.TryGetValue(name, out var sprite);
            return sprite;
        }

        public static Sprite Board(string name)
        {
            if (Boards.Count == 0)
            {
                Read(Boards, "LobbyBoards");
                Read(Boards, "ActionBoards");
            }
            return Boards[name];
        }
    }
}
