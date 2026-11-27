using UnityEngine;
using UnityEngine.Tilemaps;

namespace WoollyDefense.Maps
{
    /// <summary>
    /// 한 번 칠하면 칸 위치에 따라 짝수 · 홀수 칸 스프라이트를 번갈아 쓰는 체크무늬 타일 (바닥 · 길).
    /// 같은 줄 안에서도 가끔(VariantEvery 칸마다) 무늬가 있는 변형을 섞는다.
    /// </summary>
    [CreateAssetMenu(menuName = "WoollyDefense/Checker Tile", fileName = "CheckerTile")]
    public class CheckerTile : TileBase
    {
        [Tooltip("(x + y) 가 짝수인 칸. [0] 기본, [1..] 변형")]
        public Sprite[] Even = new Sprite[0];
        [Tooltip("(x + y) 가 홀수인 칸. [0] 기본, [1..] 변형")]
        public Sprite[] Odd = new Sprite[0];
        [Tooltip("이 값마다 한 번꼴로 변형 스프라이트를 쓴다 (0 = 안 씀)")]
        public int VariantEvery = 5;

        public Sprite Pick(Vector3Int p)
        {
            var arr = ((p.x + p.y) & 1) == 0 ? Even : Odd;
            if (arr == null || arr.Length == 0) return null;
            if (arr.Length > 1 && VariantEvery > 0)
            {
                int h = Mathf.Abs(p.x * 7 + p.y * 13 + p.x * p.y);
                if (h % VariantEvery == 0) return arr[1 + h / VariantEvery % (arr.Length - 1)];
            }
            return arr[0];
        }

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
        {
            tileData.sprite = Pick(position);
            tileData.color = Color.white;
            tileData.transform = Matrix4x4.identity;
            tileData.flags = TileFlags.LockTransform | TileFlags.LockColor;
            tileData.colliderType = Tile.ColliderType.None;
        }
    }
}
