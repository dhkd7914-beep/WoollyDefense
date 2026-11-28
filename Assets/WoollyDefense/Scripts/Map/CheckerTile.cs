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

        public Texture2D PathEdges;
        [System.NonSerialized] Sprite[] _pathSprites;
        static readonly Vector3Int[] Neighbours = { Vector3Int.up, Vector3Int.right, Vector3Int.down, Vector3Int.left };

        Sprite PathSprite(Vector3Int position, ITilemap map)
        {
            int mask = 0;
            for (int i = 0; i < Neighbours.Length; i++)
                if (map.GetTile(position + Neighbours[i]) == this) mask |= 1 << i;
            int variant = (position.x + position.y) & 1;
            int index = mask + variant * 16;
            if (_pathSprites == null) _pathSprites = new Sprite[32];
            if (_pathSprites[index] == null)
            {
                int size = PathEdges.width / 4;
                float width = Even[0].rect.width / Even[0].pixelsPerUnit;
                var rect = new Rect(index % 4 * size, (7 - index / 4) * size, size, size);
                _pathSprites[index] = Sprite.Create(PathEdges, rect, Vector2.one * 0.5f,
                    size / width, 0, SpriteMeshType.FullRect);
            }
            return _pathSprites[index];
        }

        public override void RefreshTile(Vector3Int position, ITilemap tilemap)
        {
            base.RefreshTile(position, tilemap);
            if (PathEdges == null) return;
            foreach (var offset in Neighbours)
                if (tilemap.GetTile(position + offset) == this) base.RefreshTile(position + offset, tilemap);
        }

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
            tileData.sprite = PathEdges != null && Even.Length > 0 && Even[0] != null
                ? PathSprite(position, tilemap) : Pick(position);
            tileData.color = Color.white;
            tileData.transform = Matrix4x4.identity;
            tileData.flags = TileFlags.LockTransform | TileFlags.LockColor;
            tileData.colliderType = Tile.ColliderType.None;
        }
    }
}
