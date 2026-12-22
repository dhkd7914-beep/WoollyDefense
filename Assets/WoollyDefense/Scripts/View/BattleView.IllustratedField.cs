using UnityEngine;
using UnityEngine.Tilemaps;
using WoollyDefense.Maps;

namespace WoollyDefense.View
{
    public partial class BattleView
    {
        // 원화의 길과 특수 구간은 MapBaker의 1.25m 격자를 기준으로 그렸다.
        // 전투 기록을 펼치거나 화면 비율이 바뀌어도 플레이 영역의 크기와 원점은 고정한다.
        const float FieldWidth = 11.00455f, FieldHeight = 15.16182f;
        const float FieldBottom = -1.25f;
        const int FieldPixelsX = 1069, FieldPixelsY = 1472;
        const string FieldFolder = "BattleFields/";
        SpriteRenderer _field;
        Material _fieldMaterial, _stoneMaterial;
        static readonly Rect StoneRect = new Rect(356, 430, 116, 114);
        static Tile _steppingStone;
        bool _meadowFloor;

        bool TryBuildField(string theme)
        {
            var picture = Resources.Load<Texture2D>(FieldFolder + theme);
            if (!picture || picture.width != FieldPixelsX || picture.height != FieldPixelsY) return false;
            var shader = Resources.Load<Shader>(FieldFolder + "FieldEdge");
            if (!shader) return false;
            if (!_steppingStone) _steppingStone = CreateSteppingStone();
            if (!_steppingStone) return false;

            _meadowFloor = theme == "Meadow";
            var sprite = Sprite.Create(picture, new Rect(0, 0, FieldPixelsX, FieldPixelsY),
                new Vector2(.5f, 0f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = FieldFolder + theme;
            _field = MakeSr("RegionTerrain", sprite, -31950);
            _field.transform.position = new Vector3(0f, FieldBottom);
            _fieldMaterial = new Material(shader);
            _field.sharedMaterial = _fieldMaterial;
            FitField(FieldWidth, FieldHeight);
            // 배치 칸의 색과 투명도는 기존 타일맵이 맡고 외곽만 원화에 맞춰 둥글게 자른다.
            _stoneMaterial = new Material(shader);
            _stoneMaterial.EnableKeyword("FIELD_STONE");
            _stoneMaterial.SetVector("_StoneRect", new Vector4(StoneRect.center.x, StoneRect.center.y,
                StoneRect.width * .5f, StoneRect.height * .5f));
            BindStoneMaterial(MapBaker.SlotsLayer);
            BindStoneMaterial(MapBaker.ExtraSlotsLayer);
            HideLayer(MapBaker.Deco);
            HideLayer(MapBaker.PathLayer);
            HideLayer(MapBaker.AlternatePathLayer);
            return true;

            void BindStoneMaterial(string layer)
            {
                var tiles = MapBaker.Layer(_mapGo, layer);
                if (tiles != null && tiles.TryGetComponent<TilemapRenderer>(out var renderer))
                    renderer.sharedMaterial = _stoneMaterial;
            }

            void HideLayer(string layer)
            {
                var tiles = MapBaker.Layer(_mapGo, layer);
                if (tiles != null && tiles.TryGetComponent<TilemapRenderer>(out var renderer)) renderer.enabled = false;
            }
        }

        // 긴 휴대폰과 태블릿에서도 집, 길, 디딤돌의 비율을 유지한다.
        void FitField(float width, float height)
        {
            float w = Mathf.Max(width, FieldWidth), h = Mathf.Max(height, FieldHeight);
            Vector2 size = _field.sprite.bounds.size;
            _field.transform.localScale = new Vector3(w / size.x, h / size.y, 1f);
            _fieldMaterial.SetVector("_FieldScale", new Vector4(w / FieldWidth, h / FieldHeight,
                Mathf.Clamp01((w - FieldWidth) * 2f), Mathf.Clamp01((h - FieldHeight) * 2f)));
        }

        // 양떼 마을 원화에서 클로버가 없는 윗줄 두 번째 돌을 모든 전장의 공용 타일로 사용한다.
        // 좌표는 왼쪽 아래 기준 픽셀. 잔디가 같이 보이지 않도록 돌 외곽선을 따라 잘라 쓴다.
        static Tile CreateSteppingStone()
        {
            var tex = Resources.Load<Texture2D>(FieldFolder + "Meadow");
            if (!tex || tex.width != FieldPixelsX || tex.height != FieldPixelsY) return null;
            var stone = Sprite.Create(tex, StoneRect, Vector2.one * .5f,
                FieldPixelsX / FieldWidth, 0, SpriteMeshType.FullRect);
            stone.name = "SteppingStone";
            var tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = stone;
            tile.colliderType = Tile.ColliderType.None;
            tile.flags = TileFlags.None;
            return tile;
        }

        Color StoneTint(int star, float light)
        {
            // 양떼 마을의 빈 돌과 모서리 클로버는 원화에 그려져 있다.
            if (star == 0) return new Color(light, light, light, _meadowFloor ? 0f : 1f);
            var grade = StarColor(star);
            Color baseColor = new Color32(219, 194, 164, 255);
            var tint = new Color(grade.r / baseColor.r, grade.g / baseColor.g, grade.b / baseColor.b);
            tint /= Mathf.Max(1f, tint.maxColorComponent);
            tint.a = 1f;
            return Color.Lerp(Color.white, tint, .85f);
        }

        void ReleaseField()
        {
            if (_field != null) Object.Destroy(_field.sprite);
            if (_fieldMaterial != null) Object.Destroy(_fieldMaterial);
            if (_stoneMaterial != null) Object.Destroy(_stoneMaterial);
        }
    }
}
