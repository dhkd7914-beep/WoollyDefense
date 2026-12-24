using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Tilemaps;
using WoollyDefense.Battle;
using WoollyDefense.Maps;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.View
{
    /// <summary>칸 터치 — 길게 누르면 미니언 정보, 칸 초과 교체 모드에서는 탭으로 선택.</summary>
    public class SlotTouch : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public int Slot;
        public BattleView View;
        public void OnPointerDown(PointerEventData e) => View.SlotDown(Slot);
        public void OnPointerUp(PointerEventData e) => View.SlotUp(Slot);
        public void OnPointerEnter(PointerEventData e) => View.SlotEnter(Slot);
        public void OnPointerClick(PointerEventData e) => View.SlotClick(Slot);
        public void OnBeginDrag(PointerEventData e) => View.BeginSlotDrag(Slot, e);
        public void OnDrag(PointerEventData e) => View.UpdateSlotDrag(e);
        public void OnEndDrag(PointerEventData e) => View.EndSlotDrag(e);
    }

    /// <summary>
    /// 전투 장면 렌더링 (월드 스프라이트). 런 상태(RunState)와 진행 중인 전투(BattleWorld)를 읽어 매 프레임 동기화하고,
    /// 시뮬레이션 이벤트를 숫자 · 이펙트로 바꾼다. 화면 위 숫자와 강조 문구는 InGameScreen 이 그린다.
    /// </summary>
    public partial class BattleView
    {
        public readonly GameObject Root;
        readonly RunController _rc;
        RunState S => _rc.S;
        BattleWorld W => _rc.Battle;

        // 콜백 (InGameScreen 이 UI 로 그림)
        public Action<Vector2, string, Color, float> FloatText;      // 월드 위치, 문구, 색, 크기
        public Action<int, Vector2, int> NormalDamage;
        public Action WallBroken;
        /// <summary>전투 중 재화 획득 (월드 위치, 양) — InGameScreen 이 아이콘을 재화 칸으로 날린다.</summary>
        public Action<Vector2, int> CoinGained;
        public Action<int> LongPress;                                // 칸 → 미니언 정보
        public Action ReleasePress;
        public Action<int> SlotTapped;
        public Action<string, string> BossAppear;                    // unitKey, 이름
        /// <summary>웨이브를 끝낸 마지막 처치 (월드 위치, 보스 여부) — InGameScreen 이 결과 로그 · 다음날 버튼 쪽으로 시선을 잇는다.</summary>
        public Action<Vector2, bool> FinalKill;
        /// <summary>검증용 — 화면에서 일어난 일을 순서대로 남긴다 (TempoCapture). 평소에는 null.</summary>
        public static Action<string> Trace;

        /// <summary>QA 봇이 길게 누르기를 흉내 낼 때 (실제 포인터가 눌려 있지 않아도 놓지 않음).</summary>
        public static bool SimulatedHold;
        public int PressedSlot = -1;
        float _pressTime;
        bool _infoShown;
        int _dragSource = -1, _dragTarget = -1, _dragPointer;
        RunMinion _dragMinion;
        SpriteRenderer _dragPreview;

        const int SortBg = -30000, SortPlate = -20000, SortFx = 20000;
        const float PlateScale = 0.95f, MinionVisual = 1.2f, HeroVisual = 1.12f;

        class SlotV
        {
            public SpriteRenderer Plate, Minion, Shadow, Block, Ring, Glow, Plus;
            public Tilemap Floor;
            public int FloorStar = -1;
            public Vector2 Center, Feet, PivotOffset;
            public RunMinion Shown;
            public float Pop, MergeFlash;
            public RunMinion FirstAction;
            public float NextLaunchCue;
            public bool HasAim, AimLeft;
            public float Landing;
            /// <summary>착지 뒤 찌그러졌다 튕기는 남은 시간 (소환 · 승급).</summary>
            public float Squash;
            /// <summary>합성 재료가 날아오는 동안 보여 줄 예전 성급 (0 = 없음) — 도착 프레임에 풀린다.</summary>
            public int HoldStar;
            public Vector2 Pos;
        }

        class UnitV
        {
            public GameObject Go;
            public SpriteRenderer Body, Shadow, HpBg, HpFill, EliteMark, GroundMark, HeadMark;
            public readonly TrailV HpTrail = new TrailV { Ratio = 1f, Last = 1f };   // 늑대 체력바는 첫 타격 때 나타나므로 가득 찬 데서 시작
            public BuffKind? GroundStatus, HeadStatus;
            public float Dying = -1f;
            public float Born = -1f;   // 굴에서 나온 시각 — 처음 0.22초는 흐릿하게 앞으로 쏠리며 달려 나온다
            public bool Leaving;
            public float LeaveAlpha = 1f;
            public Enemy E;
            public Sprite[] WalkFrames;
            public Vector2 LastWalkPos;
            public float LastWalkTime, WalkPhase;
            public bool Striding;
            public float Bob;
            public float DustT;
            public Vector2 ImpactOffset;
            public float ImpactTime = float.NegativeInfinity;
            public Sprite[] HitFrames;
        }

        void UpdateControlMark(UnitV unit, ref SpriteRenderer marker, ref BuffKind? current, BuffKind? next)
        {
            if (current == next) return;
            current = next;
            if (!next.HasValue)
            {
                if (marker != null) marker.enabled = false;
                return;
            }
            Sprite sprite;
            Vector3 position, scale;
            switch (next.Value)
            {
                case BuffKind.Freeze:
                    sprite = SpriteLib.Fx("PJ_Ice");
                    position = Vector3.up * 0.13f;
                    scale = new Vector3(1.05f, 0.62f, 1f);
                    break;
                case BuffKind.Slow:
                    sprite = SpriteLib.Fx("ShotWake");
                    position = Vector3.zero;
                    scale = new Vector3(0.88f, 0.38f, 1f);
                    break;
                case BuffKind.Stun:
                    sprite = SpriteLib.FieldIcon("Star");
                    position = new Vector3(0.32f, 1.03f, 0f);
                    scale = Vector3.one * 0.45f;
                    break;
                default:
                    sprite = SpriteLib.FieldIcon("Bolt");
                    position = new Vector3(0.32f, 1.03f, 0f);
                    scale = Vector3.one * 0.46f;
                    break;
            }
            if (marker == null)
            {
                marker = MakeSr("Control_" + next.Value, sprite, SortFx - 37);
                marker.transform.SetParent(unit.Go.transform, false);
            }
            marker.enabled = true;
            marker.sprite = sprite;
            marker.color = next == BuffKind.Slow ? new Color(0.44f, 0.68f, 0.85f) : Color.white;
            marker.transform.localRotation = Quaternion.identity;
            marker.transform.localPosition = position;
            marker.transform.localScale = scale;
        }

        class BarV
        {
            public GameObject Go;
            public SpriteRenderer Body, HpBg, HpFill, Crack;
            public readonly TrailV HpTrail = new TrailV();
            public float Shake, LastHp;
            public bool Broken;
            // 위기 (저체력 진입 → 기울며 삐걱) · 회복 (수리로 벗어남 → 다시 서며 맞물림)
            public bool Init, Crisis;
            public float Tilt, TiltVel, CrisisAt = -99f;
        }

        // 위기 구간: 33% 아래로 들어가면 시작, 42% 이상으로 수리돼야 끝 (경계에서 오가며 반복되지 않게).
        // 42% = 늑대 한 번 물기(2~3%) · 목수 양 수리 한 번(4%)보다 넓고, 목수 양 수리 2~3번이면 벗어나는 폭.
        const float CrisisIn = 0.34f, CrisisOut = 0.42f, CrisisTilt = 7f;
        float _viewTime;
        BattleWorld _lastWorld;
        bool _firstHitShown, _eliteAnnounced;
        float _lastRepairAt = -99f;
        int _lastRepairSrc;
        readonly Dictionary<string, float> _procShown = new Dictionary<string, float>();
        readonly Dictionary<int, float> _multiShown = new Dictionary<int, float>();

        /// <summary>체력바 잔상 — 깎인 만큼 밝은 띠가 잠깐 남았다가 따라 줄어든다 (얼마나 맞았는지 보이게).</summary>
        class TrailV
        {
            public SpriteRenderer Sr;
            public float Ratio = -1f, Last = -1f, Hold;
        }

        const float TrailHold = 0.22f, TrailSpeed = 1.6f, SquashTime = 0.32f;

        class FxV
        {
            public SpriteRenderer Sr;
            public float Life, Dur;
            public Vector3 Scale0, Scale1;
            public Color C0;
            public Vector2 Vel;
            public bool Gravity = true;
        }

        readonly SlotV[] _slots;
        readonly Dictionary<int, UnitV> _enemies = new Dictionary<int, UnitV>();
        readonly List<UnitV> _dying = new List<UnitV>();
        readonly List<SpriteRenderer> _soulBodies = new List<SpriteRenderer>();
        readonly List<BarV> _bars = new List<BarV>();
        readonly ProjectileParticles _shots;
        readonly List<FxV> _fx = new List<FxV>();
        readonly BattleParticles _particles;
        readonly ForgeBattleEffects _forge;
        readonly Stack<SpriteRenderer> _pool = new Stack<SpriteRenderer>();
        SpriteRenderer _backdrop, _hero, _heroShadow, _heroHpBg, _heroHpFill;
        readonly TrailV _heroTrail = new TrailV();
        /// <summary>전투 맵 타일맵 (Resources/Map/&lt;Key&gt;.prefab). 없으면 예전 한 장짜리 배경을 쓴다.</summary>
        GameObject _mapGo;
        SpriteRenderer _regionArt;
        // 배치 칸은 미니언의 소장 등급과 관계없이 이번 전투의 1~5성을 장비 일반~전설 색으로 표시한다.
        public static Color StarColor(int star) => UI.Pal.Grade((EquipGrade)Mathf.Clamp(star - 1, 0, (int)EquipGrade.Legendary));

        // Slot.png 세 종류의 바탕색이 달라 그대로 곱하면 초원에서 회색과 파랑이 녹색으로 기운다.
        static Color SlotBase(string mapKey) => mapKey switch
        {
            "Map_FrostHill" or "Map_TideCove" or "Map_IronKeep" => new Color32(235, 249, 255, 255),
            "Map_ShadowForest" or "Map_Amethyst" or "Map_EmberForge" => new Color32(146, 171, 171, 255),
            _ => new Color32(198, 222, 172, 255)
        };

        static readonly Color EmptySlot = new Color32(201, 191, 158, 255);
        readonly Color _slotBase;

        bool TileMap => _mapGo != null;
        HashSet<int> _previousShots = new HashSet<int>();
        HashSet<int> _seenProj = new HashSet<int>();
        float _spawnWarn = -99f;   // 마지막 출현 경고 시각 (_viewTime 기준)
        public bool ReplaceMode;

        public BattleView(RunController rc)
        {
            _rc = rc;
            Root = new GameObject("BattleView");
            var map = S.Map;

            BuildMap(map);
            _slotBase = TileMap ? SlotBase(map.Key) : (Color)new Color32(227, 212, 177, 255);
            if (!TileMap)
            {
                var theme = S.Stage.BgPath != null && S.Stage.BgPath.Contains("/") ? S.Stage.BgPath.Substring(S.Stage.BgPath.LastIndexOf('/') + 1) : "Meadow";
                _backdrop = MakeSr("Bg", SpriteLib.Background(theme), SortBg);
                _backdrop.transform.position = new Vector3(-7.6f, -3.2f, 0f);
            }

            _slots = new SlotV[map.Slots.Length];
            for (int i = 0; i < map.Slots.Length; i++)
            {
                var sv = new SlotV { Pos = map.Slots[i] };
                bool usable = S.Board.IsUsable(i);
                // 타일맵이면 칸 바닥은 Slots 레이어 타일이 그린다 (여기서는 터치 영역만)
                sv.Plate = MakeSr("Slot" + i, TileMap ? null : SpriteLib.Battle("SlotEmpty", new Vector2(0.5f, 0.45f), 100f), SortPlate);
                sv.Plate.transform.position = sv.Pos;
                sv.Plate.transform.localScale = Vector3.one * (TileMap ? 1f : PlateScale);
                if (!usable) sv.Plate.gameObject.SetActive(false);
                sv.Glow = MakeSr("Glow", SpriteLib.Fx("Glow"), SortPlate + 1);
                sv.Center = sv.Pos + Vector2.up * (TileMap ? -MapBaker.FootOffset : 0.08f);
                sv.Glow.transform.position = sv.Center;
                sv.Glow.transform.localScale = Vector3.one * 2.2f;
                sv.Glow.color = new Color(1f, 1f, 0.6f, 0f);
                sv.Shadow = MakeSr("Shadow", SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), SortPlate + 2);
                // 타원은 타일 정중앙에 놓고, 양발은 그보다 조금 앞쪽에 딛는다. 판정은 sv.Pos 그대로다.
                sv.Feet = TileMap ? sv.Center - Vector2.up * (map.CellSize * 0.09f) : sv.Pos;
                sv.Shadow.transform.position = sv.Center;
                sv.Shadow.transform.localScale = TileMap ? new Vector3(0.86f, 2f, 1f) : new Vector3(0.75f, 0.75f, 1f);
                sv.Shadow.color = new Color(1f, 1f, 1f, 0.8f);
                sv.Shadow.enabled = false;
                sv.Minion = MakeSr("Minion", null, 0);
                sv.Minion.transform.position = sv.Feet;
                sv.Ring = MakeSr("Ring", SpriteLib.Fx("SlotSelect"), SortPlate + 3);
                sv.Ring.transform.position = sv.Center;
                sv.Ring.transform.localScale = new Vector3(1.15f, 1.15f, 1f);
                sv.Ring.enabled = false;
                if (TileMap && usable)
                {
                    // 빈 칸 표시 '+' (전투 기획서 p.04) — 칸 타일 가운데
                    sv.Plus = MakeSr("Plus", SpriteLib.FieldIcon("Plus"), SortPlate + 1);
                    sv.Plus.transform.position = sv.Center;
                    sv.Plus.transform.localScale = Vector3.one * 0.3f;
                    sv.Plus.color = new Color(0.45f, 0.38f, 0.3f, 0.45f);
                }
                sv.Block = MakeSr("Block", SpriteLib.Fx("SlotBlock"), SortFx - 10);
                sv.Block.transform.position = sv.Center;
                sv.Block.transform.localScale = Vector3.one * 1.2f;
                sv.Block.enabled = false;
                if (usable)
                {
                    var col = sv.Plate.gameObject.AddComponent<BoxCollider2D>();
                    if (TileMap)
                    {
                        // 인접한 발판의 터치 범위가 겹치지 않도록 타일 중앙에 맞춘다.
                        col.size = Vector2.one * (map.CellSize * 0.98f);
                        col.offset = new Vector2(0f, -MapBaker.FootOffset);
                    }
                    else
                    {
                        col.size = new Vector2(1.4f, 1.9f) / PlateScale;
                        col.offset = new Vector2(0f, 0.75f) / PlateScale;
                    }
                    var t = sv.Plate.gameObject.AddComponent<SlotTouch>();
                    t.Slot = i;
                    t.View = this;
                }
                _slots[i] = sv;
            }

            _heroShadow = MakeSr("HeroShadow", SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), SortPlate + 5);
            _heroShadow.transform.position = map.Hero + new Vector2(0f, 0.05f);
            _heroShadow.transform.localScale = new Vector3(1.1f, 1.1f, 1f);
            _hero = MakeSr("Hero", null, 0);
            _hero.transform.position = map.Hero;
            _heroHpBg = MakeSr("HeroHpBg", SpriteLib.White, SortFx - 21);
            _heroTrail.Sr = MakeSr("HeroHpTrail", SpriteLib.White, SortFx - 20);
            _heroHpFill = MakeSr("HeroHpFill", SpriteLib.White, SortFx - 19);
            SyncHero(0f);
            if (TileMap)
            {
                BindSlotLayer(MapBaker.Layer(_mapGo, MapBaker.SlotsLayer), map);
                BindSlotLayer(MapBaker.Layer(_mapGo, MapBaker.ExtraSlotsLayer), map);
            }
            SyncSlots(0f);
            _shots = new ProjectileParticles(Root.transform, _hero.sharedMaterial, SortFx, SortPlate + 4);
            _particles = new BattleParticles(Root.transform, _hero.sharedMaterial, SortFx + 2);
            _forge = new ForgeBattleEffects(Root.transform);
        }

        SpriteRenderer MakeSr(string name, Sprite s, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root.transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = s;
            sr.sortingOrder = order;
            return sr;
        }

        SpriteRenderer Rent(Sprite s, int order)
        {
            var sr = _pool.Count > 0 ? _pool.Pop() : MakeSr("Fx", null, order);
            sr.gameObject.SetActive(true);
            sr.sprite = s;
            sr.sortingOrder = order;
            sr.color = Color.white;
            sr.flipX = false;
            sr.transform.rotation = Quaternion.identity;
            sr.transform.localScale = Vector3.one;
            return sr;
        }

        void Return(SpriteRenderer sr)
        {
            sr.gameObject.SetActive(false);
            _pool.Push(sr);
        }

        static int Order(float y) => Mathf.RoundToInt(-y * 100f);

        /// <summary>맵 프리팹을 깔고, 이번 스테이지에서 쓰지 않는 배치 칸 타일은 지운다. 마커 레이어는 숨긴다.</summary>
        void BuildMap(BattleMapInfo map)
        {
            if (!map.FromTilemap || string.IsNullOrEmpty(map.PrefabPath)) return;
            var prefab = Resources.Load<GameObject>(map.PrefabPath);
            if (prefab == null) return;
            _mapGo = UnityEngine.Object.Instantiate(prefab, Root.transform);
            _mapGo.name = "Map";
            var decor = MapBaker.Layer(_mapGo, MapBaker.Deco);
            var theme = WoollyDefense.Meta.Outgame.LobbyStageTheme(S.Stage);
            bool painted = TryBuildField(theme);
            var art = painted ? null : SpriteLib.RegionArt(theme);
            if (art != null)
            {
                _regionArt = MakeSr("RegionTerrain", art, -31950);
                if (decor != null) decor.GetComponent<TilemapRenderer>().enabled = false;
                var route = SpriteLib.RegionRoute(theme);
                var path = MapBaker.Layer(_mapGo, MapBaker.PathLayer);
                if (route != null && path != null)
                {
                    // The route texture covers cells x=-5..5 and y=-1..9.
                    var road = MakeSr("RegionRoute", route, -31900);
                    road.transform.position = new Vector3(0f, 4f * map.CellSize, 0f);
                    path.GetComponent<TilemapRenderer>().enabled = false;
                    var branch = MapBaker.Layer(_mapGo, MapBaker.AlternatePathLayer);
                    if (branch != null) branch.GetComponent<TilemapRenderer>().enabled = false;
                }
            }
            else if (!painted && decor != null)
            {
                foreach (var cell in decor.cellBounds.allPositionsWithin)
                {
                    var prop = decor.GetTile(cell);
                    if (prop == null || prop.name.Contains("Den") || prop.name.Contains("Fence") ||
                        prop.name.Contains("Plaza")) continue;
                    var offset = (Vector2)decor.GetCellCenterWorld(cell) - map.Barricade;
                    if (offset.sqrMagnitude > 16f * map.CellSize * map.CellSize) continue;
                    decor.RemoveTileFlags(cell, TileFlags.LockColor);
                    var tint = decor.GetColor(cell);
                    tint.a *= 0.68f;
                    decor.SetColor(cell, tint);
                }
            }
            if (map.HasPortal)
            {
                var portalTiles = MapBaker.Layer(_mapGo, MapBaker.PortalLayer);
                if (portalTiles != null) portalTiles.GetComponent<TilemapRenderer>().enabled = false;
                DrawPortal(map, map.PortalEntryDist, false);
                DrawPortal(map, map.PortalExitDist, true);
            }
            if (map.HasAlternatePath)
            {
                DrawEntrance(map);
                DrawEntrance(map.Route(true));
            }
            var marks = MapBaker.Layer(_mapGo, MapBaker.Markers);
            if (marks != null)
            {
                var r = marks.GetComponent<TilemapRenderer>();
                if (r != null) r.enabled = false;
            }
        }

        void BindSlotLayer(Tilemap tiles, BattleMapInfo map)
        {
            if (tiles == null || map.SlotCells == null) return;
            for (int i = 0; i < map.SlotCells.Length; i++)
            {
                var cell = map.SlotCells[i];
                if (!tiles.HasTile(cell)) continue;
                if (!S.Board.IsUsable(i))
                {
                    tiles.SetTile(cell, null);
                    continue;
                }

                if (_field != null) tiles.SetTile(cell, _steppingStone);
                tiles.RemoveTileFlags(cell, TileFlags.LockColor);
                _slots[i].Floor = tiles;
            }
        }

        void DrawPortal(BattleMapInfo map, float dist, bool exit)
        {
            var pos = map.Eval(dist);
            var gate = MakeSr(exit ? "PortalExit" : "PortalEntry", SpriteLib.FieldIcon("Altar"), SortPlate + 1);
            gate.transform.position = pos + Vector2.up * 0.27f;
            gate.transform.localScale = Vector3.one * 1.06f;
            gate.color = exit ? new Color(0.73f, 0.98f, 1f) : new Color(0.89f, 0.63f, 1f);
            var dir = map.Tangent(exit ? dist + 0.1f : dist - 0.1f);
            var arrow = MakeSr(exit ? "PortalExitArrow" : "PortalEntryArrow", SpriteLib.FieldIcon("ArrowDown"), SortPlate + 2);
            arrow.transform.position = pos + dir * (exit ? 0.66f : -0.66f);
            arrow.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg + 90f);
            arrow.transform.localScale = Vector3.one * 0.42f;
            arrow.color = gate.color;
        }

        void DrawEntrance(BattleMapInfo route)
        {
            var den = MakeSr("WolfEntrance", SpriteLib.FieldIcon("Cave"), SortBg + 10);
            den.transform.position = route.Eval(-0.68f);
            den.transform.localScale = Vector3.one * 1.2f;
        }

        public void FitBackdrop(float bottom, float top, float width)
        {
            if (_field != null)
            {
                FitField(width, top - bottom);
                return;
            }
            if (_regionArt != null)
            {
                var cam = GameRoot.I.Cam;
                float height = top - bottom;
                var artSize = _regionArt.sprite.bounds.size;
                _regionArt.transform.position = new Vector3(cam.transform.position.x, (top + bottom) * 0.5f);
                float scale = Mathf.Max(width / artSize.x, height / artSize.y);
                _regionArt.transform.localScale = new Vector3(scale, scale, 1f);
                return;
            }
            if (_backdrop == null || _backdrop.sprite == null) return;
            var size = _backdrop.sprite.bounds.size;
            _backdrop.transform.position = new Vector3(-size.x * 0.5f, bottom, 0f);
            _backdrop.transform.localScale = new Vector3(1f, (top - bottom) / size.y, 1f);
        }

        public void Dispose()
        {
            ReleaseField();
            _shots.Dispose();
            _particles.Dispose();
            UnityEngine.Object.Destroy(Root);
        }

        // ------------------------------------------------------------------ frame

        public void Update(float dt)
        {
            _viewTime += dt;
            _particles.Advance(dt);
            _forge.Advance(dt);
            BeginWaveIfNew();
            AdvanceMerges(dt);
            HandleEvents();
            // 늑대가 나오기 1초 전부터 길 입구에 빨간 화살표.
            // 간격은 화면 시간(_viewTime)으로 잰다 — 일시정지(dt = 0) 중에는 화살표가 사라지지 않으므로 새로 만들지 않는다.
            if (dt > 0f && W != null && !W.IsBossWave && !W.Ended && W.NextSpawnIn <= 1f && _viewTime - _spawnWarn > 1.6f)
            {
                _spawnWarn = _viewTime;
                WarnSpawn();
            }
            _motionTime += dt;
            var outcome = W?.Outcome ?? BattleOutcome.None;
            if(outcome==BattleOutcome.HeroDead && _visibleOutcome!=outcome)
                _forge.Cue("vanish",S.Map.Hero+Vector2.up*.42f,.97f,"hero.down");
            if (_rc.Result != null) outcome = _rc.Result.Victory ? BattleOutcome.Cleared : BattleOutcome.HeroDead;
            _outcomeTime = outcome == _visibleOutcome ? _outcomeTime + dt : 0f;
            _visibleOutcome = outcome;
            SyncHero(dt);
            if (_dragSource >= 0 && (!_rc.CanReposition || ReplaceMode)) ClearSlotDrag();
            SyncSlots(dt);
            SyncSoulSummons();
            SyncBarricades(dt);
            SyncEnemies(dt);
            SyncProjectiles();
            _shots.Flush(dt);
            UpdateFx(dt);
            if (PressedSlot >= 0 && !_infoShown && Time.unscaledTime - _pressTime >= DB.RuleFloat("MinionInfoInput", 0.4f))
            {
                _infoShown = true;
                LongPress?.Invoke(PressedSlot);
            }
        }

        float _motionTime, _outcomeTime;
        BattleOutcome _visibleOutcome;

        Sprite CurrentPose(string key, float attackPhase, float skill, float summon, float idleOffset)
        {
            if (_visibleOutcome != BattleOutcome.None)
            {
                var pose = _visibleOutcome == BattleOutcome.Cleared ? SpriteLib.Pose.Victory : SpriteLib.Pose.Defeat;
                return SpriteLib.UnitPose(key, pose, _outcomeTime / 0.56f);
            }
            if (summon > 0f) return SpriteLib.UnitPose(key, SpriteLib.Pose.Summon, 1f - summon / 0.35f);
            if (skill > 0f) return SpriteLib.UnitPose(key, SpriteLib.Pose.Skill, 1f - skill / 0.45f);
            if (attackPhase >= 0f) return SpriteLib.UnitPose(key, SpriteLib.Pose.Attack, attackPhase);
            return SpriteLib.UnitPose(key, SpriteLib.Pose.Idle, Mathf.Repeat((_motionTime + idleOffset) / SpriteLib.IdleSeconds, 1f));
        }

        static float MinionAttackPhase(MinionUnit unit)
        {
            return unit == null ? -1f : unit.BasicMotion.Phase(unit.AtkTimer);
        }

        void SyncSoulSummons()
        {
            int count = W?.SoulSummons.Count ?? 0;
            while (_soulBodies.Count > count)
            {
                int last = _soulBodies.Count - 1;
                Return(_soulBodies[last]);
                _soulBodies.RemoveAt(last);
            }
            for (int i = 0; i < count; i++)
            {
                if (i == _soulBodies.Count) _soulBodies.Add(Rent(null, SortFx));
                var spirit = W.SoulSummons[i];
                var unit = spirit.Unit;
                var body = _soulBodies[i];
                body.sprite = CurrentPose(unit.Data.UnitKey, MinionAttackPhase(unit), unit.SkillAnim,
                    Mathf.Max(0f, 0.35f - (W.Time - spirit.Born)), i * 0.13f);
                body.transform.position = unit.Pos;
                body.transform.localScale = Vector3.one * MinionVisual;
                body.sortingOrder = Order(unit.Pos.y);
                body.flipX = !spirit.FacingLeft;
                body.color = new Color(0.84f, 0.7f, 1f, Mathf.Min(0.9f, spirit.Remaining * 2f));
            }
        }

        Vector2 AttackShift(float phase, Vector2 aim)
        {
            if (phase < 0f || _visibleOutcome != BattleOutcome.None || Meta.Outgame.P?.ReduceBattleEffects == true)
                return Vector2.zero;
            // The attack pose releases at frame 4 of 12, on the simulation's strike.
            const float contact = 4f / 12f;
            float recovery = Mathf.Clamp01((phase - contact) / (1f - contact));
            float shift = phase < contact ? -0.12f * phase / contact : 0.29f * (1f - recovery) * (1f - recovery);
            return aim.normalized * shift;
        }

        void SyncHero(float dt)
        {
            var hero = W?.Hero;
            float phase = hero == null ? -1f : hero.BasicMotion.Phase(hero.AtkTimer);
            float ab = W?.Hero.AbilityAnim ?? 0f;
            float s = S.HeroDef.Scale * HeroVisual;
            _hero.sprite = CurrentPose(S.HeroDef.Key, phase, ab, Mathf.Max(0f, 0.35f - _motionTime), 0f);
            if (phase >= 0f && Mathf.Abs(hero.BasicAim.x - hero.Pos.x) > 0.02f)
                _hero.flipX = hero.BasicAim.x > hero.Pos.x;
            _hero.transform.position = S.Map.Hero + (phase >= 0f && ab <= 0f
                ? AttackShift(phase, hero.BasicAim - hero.Pos) : Vector2.zero);
            _hero.transform.localScale = Vector3.one * s;
            _hero.sortingOrder = Order(S.Map.Hero.y);
            float hurt = W?.Hero.HurtFlash ?? 0f;
            if (hurt > 0f && _visibleOutcome == BattleOutcome.None && Meta.Outgame.P?.ReduceBattleEffects != true)
            {
                var frames = SpriteLib.HitFrames(S.HeroDef.Key);
                if (frames != null) _hero.sprite = SpriteLib.SamplePose(frames, 1f - hurt / 0.15f);
            }
            _hero.color = hurt > 0f && Meta.Outgame.P?.ReduceBattleEffects == true ? new Color(1f, 0.55f, 0.55f) : Color.white;
            float ratio = Mathf.Clamp01(S.HeroHp / Mathf.Max(1f, S.HeroMaxHp));
            SetBar(_heroHpBg, _heroHpFill, S.Map.Hero + new Vector2(0f, -0.2f), 1.3f, 0.12f, ratio, WoollyDefense.UI.Pal.HeroHealth(ratio), _heroTrail, dt);
        }

        void SetBar(SpriteRenderer bg, SpriteRenderer fill, Vector2 center, float w, float h, float ratio, Color c, TrailV trail = null, float dt = 0f)
        {
            // SpriteLib.White = 1 월드 단위 정사각형 → 스케일이 곧 크기
            bg.transform.position = center;
            bg.transform.localScale = new Vector3(w + 0.08f, h + 0.08f, 1f);
            bg.color = new Color(0.17f, 0.15f, 0.2f, 0.95f);
            fill.transform.position = center + new Vector2(-w * (1f - ratio) / 2f, 0f);
            fill.transform.localScale = new Vector3(Mathf.Max(0.0001f, w * ratio), h, 1f);
            fill.color = c;
            if (trail?.Sr == null) return;
            // 회복이면 바로 따라 오르고, 깎이면 잠깐 머물렀다가 줄어든다 (연달아 맞으면 머무는 시간을 다시 센다)
            if (trail.Ratio < 0f || ratio >= trail.Ratio) { trail.Ratio = ratio; trail.Hold = 0f; }
            else
            {
                if (ratio < trail.Last - 0.0001f) trail.Hold = 0f;
                trail.Hold += dt;
                if (trail.Hold >= TrailHold) trail.Ratio = Mathf.Max(ratio, trail.Ratio - TrailSpeed * dt);
            }
            trail.Last = ratio;
            bool show = trail.Ratio > ratio + 0.002f && bg.enabled;
            trail.Sr.enabled = show;
            if (!show) return;
            trail.Sr.transform.position = center + new Vector2(-w * (1f - trail.Ratio) / 2f, 0f);
            trail.Sr.transform.localScale = new Vector3(Mathf.Max(0.0001f, w * trail.Ratio), h, 1f);
            trail.Sr.color = new Color(1f, 0.94f, 0.8f, 0.95f);
        }

        void SyncSlots(float dt)
        {
            for (int i = 0; i < _slots.Length; i++) SyncSlot(i, dt);
        }

        void SyncFloor(int i, SlotV sv, int star)
        {
            if (sv.FloorStar == star) return;
            sv.FloorStar = star;
            // 타일맵은 실제 좌표, 예전 두 열 배치판은 행과 열을 더해 빈칸 명도를 번갈아 준다.
            var cell = TileMap ? S.Map.SlotCells[i] : new Vector3Int(i % 2, i / 2, 0);
            float light = star == 0 && ((cell.x + cell.y) & 1) != 0 ? 0.92f : 1f;
            if (_field != null && sv.Floor != null)
            {
                sv.Floor.SetColor(cell, StoneTint(star, light));
                return;
            }
            Color face = star == 0 ? EmptySlot : StarColor(star);
            var tint = new Color(face.r / _slotBase.r, face.g / _slotBase.g, face.b / _slotBase.b);
            // 어두운 원화에서 한 채널만 잘려 색상이 바뀌지 않게 세 채널을 같이 낮춘다.
            tint *= light / Mathf.Max(1f, tint.maxColorComponent);
            tint.a = 1f;
            if (sv.Floor != null) sv.Floor.SetColor(cell, tint);
            else if (!TileMap)
            {
                sv.Plate.sprite = SpriteLib.Battle(star > 0 ? "SlotPlate" : "SlotEmpty", new Vector2(0.5f, 0.45f), 100f);
                sv.Plate.color = tint;
            }
        }

        // 160px 대기 원화에서 양발의 가운데와 발바닥 높이를 잰다 (좌상단 기준).
        // 바닥에 닿는 무기는 제외하고, 발이 가려진 여신램은 옷자락의 접지점을 쓴다.
        // 반전과 착지에도 이 점을 고정해 공격 자세나 머리 크기가 배치에 영향을 주지 않게 한다.
        static Vector2 MinionFootOffset(string key)
        {
            float x = key switch
            {
                "10101_MeeLam" => 79.5f,
                "10102_BowLam" => 77.5f,
                "10103_WizLam" => 79.5f,
                "10104_MedicLam" => 81.5f,
                "10201_SwordLam" => 97.0f,
                "10202_DancerLam" => 78.5f,
                "10203_SlingLam" => 84.5f,
                "10204_RobeLam" => 92.0f,
                "10301_TankLam" => 99.5f,
                "10302_BoomLam" => 95.5f,
                "10303_DeliveryLam" => 71.5f,
                "10304_WitchLam" => 84.5f,
                "10401_DarkLam" => 95.0f,
                "10402_ShadowLam" => 91.0f,
                "10403_WindLam" => 77.0f,
                "10501_IdolLam" => 66.0f,
                "10502_AngelLam" => 79.5f,
                "10503_ArcLam" => 76.0f,
                "10601_GoddessLam" => 104.0f,
                "10602_PaladinLam" => 96.5f,
                "20003_GunSheep" => 90.5f,
                _ => 80f
            };
            float bottom = key == "10303_DeliveryLam" ? 148f : 145f;
            return new Vector2(80f - x, bottom - 160f * 0.99f) * (SpriteLib.UnitFrameMeters / 160f);
        }

        static Vector2 ScaledOffset(Vector2 offset, bool flip, Vector3 scale) =>
            new Vector2(offset.x * (flip ? -scale.x : scale.x), offset.y * scale.y);

        static float MinionScale(RunMinion m) => m.Def.Scale * MinionVisual;

        void SyncSlot(int i, float dt)
        {
            var sv = _slots[i];
            var m = S.Board.Slots[i];
            if (m != sv.Shown)
            {
                sv.Shown = m;
                sv.HasAim = false;
                if (m != null)
                {
                    sv.PivotOffset = MinionFootOffset(m.UnitKey);
                    sv.Pop = 0.35f;
                }
            }
            sv.Pop = Mathf.Max(0f, sv.Pop - dt);
            sv.MergeFlash = Mathf.Max(0f, sv.MergeFlash - dt);
            bool has = m != null;
            if (sv.Plus != null) sv.Plus.enabled = !has;
            int star = ShownStar(i);
            SyncFloor(i, sv, star);
            sv.Minion.enabled = has;
            sv.Shadow.enabled = has;
            if (has)
            {
                // 합성 재료 도착 전에는 소환 동작을 보류하고, 도착할 때 착지와 발판 색을 맞춘다.
                if (sv.HoldStar > 0) sv.Pop = 0f;
                float sc = MinionScale(m);
                MinionUnit unit = null;
                if (W != null)
                    foreach (var mu in W.Minions)
                        if (mu.Slot == i && mu.Data == m) { unit = mu; break; }
                float attackPhase = MinionAttackPhase(unit);
                float skill = unit?.SkillAnim ?? 0f;
                if (attackPhase >= 0f && skill <= 0f && Mathf.Abs(unit.BasicAim.x - sv.Pos.x) > 0.02f)
                {
                    sv.HasAim = true;
                    sv.AimLeft = unit.BasicAim.x > sv.Pos.x;
                }
                sv.Minion.sprite = CurrentPose(m.UnitKey, attackPhase, skill, sv.Pop, i * 0.13f);
                sv.Landing = Mathf.Max(0f, sv.Landing - dt);
                // 공중에서는 살짝 길쭉하게, 착지하면 납작하게 눌렸다가 두어 번 출렁이며 선다 (승급한 양이 '쿵' 하고 내려앉게)
                float squash = 0f;
                if (Meta.Outgame.P?.ReduceBattleEffects != true)
                {
                    if (sv.Landing > 0f) squash = -0.1f * Mathf.Sin(Mathf.PI * sv.Landing / 0.28f);
                    else if (sv.Squash > 0f)
                    {
                        sv.Squash = Mathf.Max(0f, sv.Squash - dt);
                        float t = 1f - sv.Squash / SquashTime;
                        squash = 0.2f * (1f - t) * Mathf.Cos(t * Mathf.PI * 2.5f);
                    }
                }
                else sv.Squash = 0f;
                var scale = new Vector3(sc * (1f + squash), sc * (1f - squash), 1f);
                sv.Minion.transform.localScale = scale;
                float lift = Mathf.Sin(Mathf.PI * sv.Landing / 0.28f) * 0.46f;
                Vector2 shift = attackPhase >= 0f && skill <= 0f ? AttackShift(attackPhase, unit.BasicAim - sv.Pos) : Vector2.zero;
                sv.Minion.flipX = sv.HasAim ? sv.AimLeft : sv.Pos.x < 0f;
                sv.Minion.transform.position = sv.Feet + ScaledOffset(sv.PivotOffset, sv.Minion.flipX, scale)
                    + Vector2.up * lift + shift;
                sv.Minion.sortingOrder = Order(sv.Pos.y);
            }
            bool blocked = W != null && W.IsSlotBlocked(i) && has;
            sv.Block.enabled = blocked;
            if (blocked) sv.Block.transform.localScale = Vector3.one * (1.15f + Mathf.Sin(Time.time * 8f) * 0.05f);
            sv.Minion.color = blocked ? new Color(0.65f, 0.55f, 0.8f) : Color.white;
            if (_dragSource == i) sv.Minion.color = new Color(1f, 1f, 1f, 0.4f);
            bool dropTarget = _dragTarget == i;
            bool ring = PressedSlot == i && has;
            bool replace = ReplaceMode && has;
            sv.Ring.enabled = ring || replace || dropTarget;
            float held = ring ? Mathf.Clamp01((Time.unscaledTime - _pressTime) / Mathf.Max(0.01f, DB.RuleFloat("MinionInfoInput", 0.4f))) : 1f;
            sv.Ring.transform.localScale = Vector3.one * Mathf.Lerp(0.72f, 1.15f, held);
            if (dropTarget) sv.Ring.color = new Color(0.65f, 1f, 0.52f);
            else if (replace) sv.Ring.color = new Color(1f, 1f, 1f, 0.5f + 0.5f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f)));
            else sv.Ring.color = new Color(1f, 0.9f, 0.3f);
            var gc = sv.Glow.color;
            gc.a = Mathf.Max(sv.MergeFlash / 0.6f, 0f) * 0.9f;
            // 승급하고 아직 첫 행동 전인 양 — 전투 중에는 발밑이 은은하게 깜빡여 눈으로 따라갈 수 있게
            if (has && sv.FirstAction == m && sv.HoldStar == 0 && W != null && !W.Ended)
                gc.a = Mathf.Max(gc.a, 0.22f + 0.14f * Mathf.Sin(_viewTime * 6f));
            sv.Glow.color = gc;
        }

        void SyncBarricades(float dt)
        {
            // 전투 중이면 시뮬레이션, 아니면 런 상태(이월 내구도)로 그린다
            var list = new List<(float d, float hp, float max)>();
            if (W != null) foreach (var b in W.Barricades) list.Add((b.Dist, b.Hp, b.Max));
            else
            {
                list.Add((S.Map.BarricadeDist, S.BarricadeHp, S.BarricadeMax));
                float d = S.Map.BarricadeDist;
                foreach (var ex in S.Extras) { d = Mathf.Max(1f, d - 1.15f); list.Add((d, ex.Hp, ex.Max)); }
            }
            while (_bars.Count < list.Count)
            {
                var bv = new BarV { Go = new GameObject("Barricade") };
                bv.Go.transform.SetParent(Root.transform, false);
                bv.Body = bv.Go.AddComponent<SpriteRenderer>();
                bv.Body.sprite = SpriteLib.Unit("90001_Barricade");
                var crack = new GameObject("Crack");
                crack.transform.SetParent(bv.Body.transform, false);
                bv.Crack = crack.AddComponent<SpriteRenderer>();
                bv.HpBg = MakeSr("BarHpBg", SpriteLib.White, SortFx - 31);
                bv.HpTrail.Sr = MakeSr("BarHpTrail", SpriteLib.White, SortFx - 30);
                bv.HpFill = MakeSr("BarHpFill", SpriteLib.White, SortFx - 29);
                bv.HpBg.transform.SetParent(bv.Go.transform, true);
                bv.HpTrail.Sr.transform.SetParent(bv.Go.transform, true);
                bv.HpFill.transform.SetParent(bv.Go.transform, true);
                bv.Shake = 0.3f;
                _bars.Add(bv);
            }
            for (int i = 0; i < _bars.Count; i++)
            {
                var bv = _bars[i];
                bool on = i < list.Count && (i == 0 || list[i].hp > 0f);
                bv.Go.SetActive(on);
                if (!on) continue;
                var (dist, hp, max) = list[i];
                var pos = S.Map.Eval(dist);
                float y = pos.y;
                // 울타리는 길을 가로질러 선다 (가로로 걷는 구간이면 세워서 돌린다)
                var tan = S.Map.Tangent(dist);
                bool across = Mathf.Abs(tan.x) > Mathf.Abs(tan.y);
                float r = Mathf.Clamp01(hp / Mathf.Max(1f, max));
                bool alive = hp > 0.5f;
                bool rubble = !alive && Meta.Outgame.P?.ReduceBattleEffects!=true;
                if(bv.Broken!=rubble)
                {
                    bv.Broken=rubble;
                    bv.Body.sprite=rubble?SpriteLib.ForgeShot("BrokenFence"):SpriteLib.Unit("90001_Barricade");
                }
                float shake = 0f;
                if (W != null && i < W.Barricades.Count && W.Barricades[i].HitFlash > 0f)
                {
                    shake = 0.04f;
                    if (alive && hp < bv.LastHp) Sound.Play("FenceHit", 0.56f, 0.23f);
                }
                if(alive && bv.LastHp>max*.66f && hp<=max*.66f)
                    _forge.Cue("chipwood",pos,.68f,"wall.crack");
                bv.LastHp = hp;
                bv.Shake = Mathf.Max(0f, bv.Shake - dt);
                UpdateCrisis(bv, pos, r, alive, dt);
                float pop = bv.Shake > 0f ? 1f + bv.Shake : 1f;
                if (Meta.Outgame.P?.ReduceBattleEffects == true) shake = 0f;
                bv.Go.transform.position = new Vector3(pos.x + Mathf.Sin(Time.time * 60f) * shake, y, 0f);
                // 위기 중에는 기운 채로 바람에 조금씩 흔들린다 (소리는 진입할 때 한 번만)
                float sway = bv.Crisis ? Mathf.Sin(_viewTime * 2.3f) * 1.2f : 0f;
                bv.Body.transform.localRotation = Quaternion.Euler(0f, 0f, (across ? 90f : 0f) + bv.Tilt + sway);
                // 타일 한 칸 폭에 맞춘다 (원본 울타리 시안 2.7m)
                float wScale = TileMap ? S.Map.CellSize * 1.12f / 2.7f : 1f;
                bv.Body.transform.localScale = new Vector3((i == 0 ? 1f : 0.85f) * wScale, TileMap ? 0.75f : 1f, 1f) * pop;
                bv.Body.sortingOrder = Order(y) - 5;
                // 파손 3단계 (100~67 온전 · 66~34 금 · 33~1 파손 · 0 무너짐)
                bv.Body.color = !alive ? new Color(0.45f, 0.35f, 0.3f, 0.45f) : r > 0.66f ? Color.white : r > 0.33f ? new Color(0.95f, 0.88f, 0.8f) : new Color(0.9f, 0.72f, 0.65f);
                // 파손 단계 겹침 그림 — 금 1개 / 금 3개 (무너지면 반투명만)
                if(rubble)bv.Body.color=new Color(1f,.97f,.91f,.94f);
                bv.Crack.sprite = !alive || r > 0.66f ? null : SpriteLib.Unit(r > 0.33f ? "90001_Barricade_Crack1" : "90001_Barricade_Crack3");
                bv.Crack.sortingOrder = bv.Body.sortingOrder + 1;
                var c = r > 0.66f ? new Color(0.36f, 0.78f, 0.35f) : r > 0.33f ? new Color(0.98f, 0.8f, 0.25f) : new Color(0.9f, 0.3f, 0.28f);
                bv.HpBg.enabled=bv.HpFill.enabled=bv.HpTrail.Sr.enabled=!rubble;
                if(rubble)continue;
                SetBar(bv.HpBg, bv.HpFill, pos + new Vector2(0f, across ? 1.05f : 0.75f), TileMap ? 1.2f : 1.6f, 0.16f, r, c, bv.HpTrail, dt);
            }
        }

        void SyncEnemies(float dt)
        {
            if (W != null)
            {
                foreach (var e in W.Enemies)
                {
                    if (e.Dead) continue;
                    if (!_enemies.TryGetValue(e.Id, out var uv))
                    {
                        uv = new UnitV { Go = new GameObject("Enemy" + e.Id), E = e, Bob = UnityEngine.Random.value * 6f };
                        uv.WalkFrames = SpriteLib.EnemyWalkFrames(e.Def.Key);
                        uv.HitFrames = SpriteLib.HitFrames(e.Def.Key);
                        uv.LastWalkPos = e.Pos;
                        uv.LastWalkTime = W.Time + e.RetreatT;
                        uv.WalkPhase = Mathf.Repeat(e.Id * 0.381966f, 1f);
                        uv.Go.transform.SetParent(Root.transform, false);
                        uv.Shadow = MakeSr("Shadow", SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), SortPlate + 4);
                        uv.Shadow.transform.SetParent(uv.Go.transform, false);
                        uv.Shadow.transform.localScale = new Vector3(0.7f, 0.7f, 1f) * (e.IsBoss ? 1.8f : 1f);
                        var body = new GameObject("Body");
                        body.transform.SetParent(uv.Go.transform, false);
                        uv.Body = body.AddComponent<SpriteRenderer>();
                        uv.Body.sprite = SpriteLib.EnemyPose(e.Def.Key, SpriteLib.Pose.Idle, 0f);
                        uv.HpBg = MakeSr("HpBg", SpriteLib.White, SortFx - 41);
                        uv.HpTrail.Sr = MakeSr("HpTrail", SpriteLib.White, SortFx - 40);
                        uv.HpFill = MakeSr("HpFill", SpriteLib.White, SortFx - 39);
                        uv.HpBg.transform.SetParent(uv.Go.transform, true);
                        uv.HpTrail.Sr.transform.SetParent(uv.Go.transform, true);
                        uv.HpFill.transform.SetParent(uv.Go.transform, true);
                        if (e.IsElite && !e.IsBoss)
                        {
                            uv.EliteMark = MakeSr("EliteMark", SpriteLib.FieldIcon("Star"), SortFx - 38);
                            uv.EliteMark.transform.SetParent(uv.Go.transform, false);
                            uv.EliteMark.transform.localScale = Vector3.one * 0.32f;
                        }
                        _enemies[e.Id] = uv;
                        // 등장 — 굴 입구에서 흙먼지가 한 번 터진다 (튀어나오는 게 아니라 달려 나오는 것이 보이게)
                        uv.Born = _viewTime;
                        if (Meta.Outgame.P?.ReduceBattleEffects != true)
                            _shots.Play("Dust", e.Pos + new Vector2(0f, 0.08f), 0.4f, 0.55f, 1.25f, Vector2.up * 0.35f, new Color(0.78f, 0.66f, 0.5f, 0.7f));
                    }
                }
            }
            var gone = new List<int>();
            foreach (var kv in _enemies)
            {
                var uv = kv.Value;
                var e = uv.E;
                if (e.Dead || W == null)
                {
                    if (uv.Dying < 0f)
                    {
                        uv.Dying = 0.35f;
                        // 쓰러지지 않고 물러나던 늑대 — 지금 흐려진 만큼에서 이어 사라진다 (쓰러지는 자세 없음)
                        uv.Leaving = !e.Dead;
                        uv.LeaveAlpha = e.Retreating ? Mathf.Clamp01(1f - e.RetreatT * 0.6f) : 1f;
                        _dying.Add(uv);
                    }
                    gone.Add(kv.Key);
                    continue;
                }
                bool walking = !e.InQueue && !e.Stopped && e.KnockDur <= 0f;
                bool rushing = walking && e.Rushing;
                uv.Bob += dt * (walking ? (rushing ? 22f : 12f) : 3f);
                float attackPhase = e.Stopped || walking || (e.Retreating && uv.WalkFrames != null)
                    ? -1f : e.BasicMotion.Phase(e.AtkTimer);
                bool attacking = attackPhase >= 0f;
                float phase = attacking ? attackPhase : Mathf.Repeat((_motionTime + e.Id * 0.13f) / SpriteLib.IdleSeconds, 1f);
                if (uv.WalkFrames != null)
                {
                    // Keep the same cel between simulation ticks, including high refresh-rate displays.
                    float clock = W.Time + e.RetreatT;
                    if (clock > uv.LastWalkTime)
                    {
                        float distance = Vector2.Distance(e.Pos, uv.LastWalkPos);
                        uv.Striding = distance > 0.0001f && !attacking && !e.Stopped && e.KnockDur <= 0f;
                        if (uv.Striding)
                        {
                            float stride = 1.05f * Mathf.Max(0.1f, e.Def.Scale);
                            float advance = Mathf.Min(distance / stride, (clock - uv.LastWalkTime) * 3.65f);
                            uv.WalkPhase = Mathf.Repeat(uv.WalkPhase + advance, 1f);
                        }
                        uv.LastWalkTime = clock;
                        uv.LastWalkPos = e.Pos;
                    }
                }
                uv.Body.sprite = uv.Striding && !attacking && !e.Stopped && e.KnockDur <= 0f
                    ? SpriteLib.SamplePose(uv.WalkFrames, uv.WalkPhase)
                    : SpriteLib.EnemyPose(e.Def.Key, attacking ? SpriteLib.Pose.Attack : SpriteLib.Pose.Idle, phase);
                float hitPhase = (_viewTime - uv.ImpactTime) / 0.26f;
                if (hitPhase < 1f && uv.HitFrames != null)
                    uv.Body.sprite = SpriteLib.SamplePose(uv.HitFrames, hitPhase);
                float baseScale = e.Def.Scale * (e.IsBoss ? 1.6f : 1f);
                float hop = walking && uv.WalkFrames == null ? Mathf.Abs(Mathf.Sin(uv.Bob)) * (rushing ? 0.042f : 0.025f) : 0f;
                uv.Go.transform.position = e.Pos;
                float recoil = Mathf.Clamp01(1f - (_viewTime - uv.ImpactTime) / 0.16f);
                Vector2 offset = uv.ImpactOffset * (recoil * recoil);
                uv.Body.transform.localPosition = offset + Vector2.up * hop;
                // 맞는 순간 납작하게 눌렸다가 돌아온다 — 밀려난 거리(치명타 · 보스 반영)에 비례
                float squash = Mathf.Clamp01(1f - (_viewTime - uv.ImpactTime) / 0.14f);
                float flat = 0.45f * uv.ImpactOffset.magnitude * squash * squash;
                float born = uv.Born < 0f ? 1f : Mathf.Clamp01((_viewTime - uv.Born) / 0.22f);
                float lean = Meta.Outgame.P?.ReduceBattleEffects == true ? 0f : 0.22f * (1f - born) * (1f - born);
                uv.Body.transform.localScale = new Vector3(baseScale * (1f + flat + lean), baseScale * (1f - flat - lean * 0.5f), 1f);
                // 가로로 걷는 구간에서는 걷는 쪽을 보게 뒤집는다 (후퇴 중엔 반대)
                var heading = W.HeadingOf(e) * (e.Retreating ? -1f : 1f);
                if (Mathf.Abs(heading.x) > 0.5f) uv.Body.flipX = heading.x > 0f;
                // 등장 돌진 — 굴에서 달려 나오는 동안 발밑 흙먼지 (튀어나오는 게 아니라 달려오는 게 보이게)
                if (rushing && (uv.DustT -= dt) <= 0f)
                {
                    uv.DustT = 0.06f;
                    _shots.Play("Dust", e.Pos + new Vector2(UnityEngine.Random.Range(-0.18f, 0.18f), 0.05f), 0.32f, 0.3f, 0.8f,
                        -heading * 0.8f + Vector2.up * 0.3f, new Color(0.78f, 0.66f, 0.5f, 0.6f));
                }
                uv.Body.sortingOrder = Order(e.Pos.y);
                Color tint = Color.white;
                BuffKind? ground = null, head = null;
                bool burning = false;
                foreach (var buff in e.Buffs)
                {
                    switch (buff.Kind)
                    {
                        case BuffKind.Freeze: ground = BuffKind.Freeze; break;
                        case BuffKind.Slow: ground ??= BuffKind.Slow; break;
                        case BuffKind.Stun: head = BuffKind.Stun; break;
                        case BuffKind.Paralyze: head ??= BuffKind.Paralyze; break;
                        case BuffKind.Burn: burning = true; break;
                    }
                }
                if(e.AuraSlow>0f)ground??=BuffKind.Slow;
                if(ground==BuffKind.Slow && uv.GroundStatus!=ground)
                    _forge.Cue("slow",e.Pos,.54f,e.AuraSlow>0f?"aura":"slow");
                if (ground == BuffKind.Freeze) tint = new Color(0.6f, 0.9f, 1f);
                else if (head == BuffKind.Paralyze) tint = new Color(1f, 1f, 0.55f);
                else if (head == BuffKind.Stun) tint = new Color(0.75f, 0.75f, 0.75f);
                else if (burning) tint = new Color(1f, 0.75f, 0.55f);
                else if (ground == BuffKind.Slow) tint = new Color(0.8f, 0.9f, 1f);
                UpdateControlMark(uv, ref uv.GroundMark, ref uv.GroundStatus, ground);
                UpdateControlMark(uv, ref uv.HeadMark, ref uv.HeadStatus, head);
                if (ground == BuffKind.Slow)
                {
                    uv.GroundMark.transform.localPosition = (Vector3)(-heading * 0.38f + Vector2.up * 0.06f);
                    uv.GroundMark.transform.right = heading;
                }
                if (e.HitFlash > 0f && (hitPhase >= 1f || uv.HitFrames == null)) tint = Color.Lerp(tint, new Color32(255, 188, 171, 255), 0.8f);
                if (e.Retreating) tint.a = Mathf.Clamp01(1f - e.RetreatT * 0.6f);
                if (born < 1f) tint.a *= Mathf.Lerp(0.25f, 1f, born);
                uv.Body.color = tint;
                float r = e.HpRatio;
                Bounds body = uv.Body.bounds;
                var barCenter = new Vector2(body.center.x, body.min.y - 0.23f);
                bool showHp = (r < 0.999f || uv.EliteMark != null) && !e.IsBoss && !e.Retreating;
                if (uv.EliteMark != null)
                {
                    uv.EliteMark.enabled = showHp;
                    uv.EliteMark.transform.position = barCenter + Vector2.down * 0.25f;
                    uv.EliteMark.color = new Color(1f, 1f, 1f, tint.a);
                }
                uv.HpBg.enabled = uv.HpFill.enabled = showHp;
                if (showHp) SetBar(uv.HpBg, uv.HpFill, barCenter, 0.8f, 0.1f, r, e.IsElite ? new Color(0.95f, 0.55f, 0.2f) : new Color(0.9f, 0.3f, 0.28f), uv.HpTrail, dt);
                else uv.HpTrail.Sr.enabled = false;
            }
            foreach (var id in gone) _enemies.Remove(id);
            for (int i = _dying.Count - 1; i >= 0; i--)
            {
                var uv = _dying[i];
                uv.Dying -= dt;
                float k = Mathf.Clamp01(uv.Dying / 0.35f);
                float impactAge = _viewTime - uv.ImpactTime;
                if (impactAge <= 0.35f)
                    uv.Body.transform.localPosition = uv.ImpactOffset * k;
                if (!uv.Leaving) uv.Body.sprite = impactAge < 0.075f && uv.HitFrames != null
                    ? SpriteLib.SamplePose(uv.HitFrames, impactAge / 0.26f)
                    : SpriteLib.EnemyPose(uv.E.Def.Key, SpriteLib.Pose.Defeat, 1f - k);
                uv.Body.color = new Color(1f, 1f, 1f, uv.Leaving ? uv.LeaveAlpha * k : k);
                uv.Body.transform.localScale *= 1f - dt * 1.5f;
                uv.HpBg.enabled = uv.HpFill.enabled = uv.HpTrail.Sr.enabled = false;
                uv.Shadow.color = new Color(1f, 1f, 1f, k);
                if (uv.EliteMark != null) uv.EliteMark.enabled = false;
                if (uv.GroundMark != null) uv.GroundMark.enabled = false;
                if (uv.HeadMark != null) uv.HeadMark.enabled = false;
                if (uv.Dying <= 0f)
                {
                    UnityEngine.Object.Destroy(uv.Go);
                    _dying.RemoveAt(i);
                }
            }
        }

        static string ShotAccent(string key)
        {
            switch (key)
            {
                case "PJ_Bullet":
                case "PJ_Meteor": return "ImpactSpark";
                case "PJ_FrostShard":
                case "PJ_Ice": return "ImpactCrystal";
                case "PJ_MagicOrb":
                case "PJ_SoulOrb":
                case "PJ_Illusion": return "ImpactArcane";
                default: return "ImpactSteel";
            }
        }

        static Color ShotTint(string accent)
        {
            switch (accent)
            {
                case "ImpactSpark": return new Color32(249, 187, 105, 255);
                case "ImpactCrystal": return new Color32(159, 211, 222, 255);
                case "ImpactArcane": return new Color32(205, 158, 202, 255);
                default: return new Color32(213, 219, 196, 255);
            }
        }

        static readonly Color MagicMissileTint = new Color32(189, 153, 255, 255);

        readonly Dictionary<string,string> _flightIds=new Dictionary<string,string>();
        string FlightId(string key)
        {
            if(!_flightIds.TryGetValue(key,out var id))_flightIds[key]=id="Flight/"+key;
            return id;
        }

        void SyncProjectiles()
        {
            _seenProj.Clear();
            if (W != null)
            {
                foreach (var zone in W.SporeZones)
                    _shots.Draw("SporeZone", zone.Center, Vector2.one * (zone.Radius * 2f), 0f, Color.white);
                if (!W.Ended)
                    foreach (var ally in W.Minions)
                        if (ally.CheerRemaining > 0f)
                            _shots.Draw("PJ_CheerMushroom", ally.Pos + Vector2.up * 1.48f,
                                Vector2.one * 0.5f, 0f, Color.white);
                foreach (var p in W.Projectiles)
                {
                    if (p.Move == "Fixed" || p.Move == "Instant" || p.Done) continue;
                    _seenProj.Add(p.Id);
                    if (!_previousShots.Contains(p.Id))
                    {
                        if (p.Def.Key == "PJ_Arrow") Sound.Play("BowRelease", 0.60f, 0.17f, 0.035f);
                        if (p.Def.Key == "PJ_Bullet") Sound.Play("GunPop", 0.56f, 0.19f);
                        if (p.Src.Minion != null && p.Src.Minion.Slot >= 0 && p.Src.Minion.Slot < _slots.Length)
                        {
                            var sourceSlot = _slots[p.Src.Minion.Slot];
                            // 연출 제안값. 연사와 다중 발사는 칸마다 한 번씩만 강조한다.
                            if (!W.Ended && sourceSlot.HoldStar == 0 && _viewTime >= sourceSlot.NextLaunchCue &&
                                Meta.Outgame.P?.ReduceBattleEffects != true && S.Board.Slots[p.Src.Minion.Slot] == p.Src.Minion.Data)
                            {
                                sourceSlot.NextLaunchCue = _viewTime + 0.55f;
                                var tint = RoleColor(p.Src.Minion.Tag);
                                tint.a = 0.58f;
                                _shots.Play("SelectRing", sourceSlot.Pos, 0.22f, 0.38f, 0.88f, Vector2.zero, tint);
                            }
                            if (sourceSlot.FirstAction == p.Src.Minion.Data && !HighlightsSupport(p.Src.Minion.Tag))
                            {
                                var tip = p.Origin + p.Dir * 0.25f;
                                _shots.Play("Glow", tip, 0.13f, 0.6f, 0.18f,
                                    Vector2.zero, RoleColor(p.Src.Minion.Tag));
                            }
                        }
                        var accent = ShotAccent(p.Def.Key);
                        if (!_forge.Launch(p) && p.Def.Key != "PJ_Arrow" && p.Def.Key != "PJ_FrostShard")
                            PlayCast(accent, p.Origin, 0.14f, 0.68f * p.Scale);
                        if (p.Def.Key == "PJ_Bullet")
                            _particles.Burst(BattleParticles.Shape.Spark, p.Origin, p.Dir, ShotTint(accent),
                                3, 32f, 2.4f, 0.10f);
                    }
                    var pos = p.Pos;
                    var dir = p.Dir;
                    bool arcing = p.Move == "Arc" || p.Move == "GroundArc";
                    if (arcing)
                    {
                        float total = Mathf.Max(0.5f, (p.TargetPos - p.Origin).magnitude);
                        float k = Mathf.Clamp01(p.Traveled / total);
                        pos += new Vector2(0f, Mathf.Sin(k * Mathf.PI) * total * 0.25f);
                        dir = (dir + Vector2.up * (0.25f * Mathf.PI * Mathf.Cos(k * Mathf.PI))).normalized;
                    }
                    float heading = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                    float angle = arcing && p.Def.Key != "PJ_Meteor" ? -p.Life * 900f : heading;
                    bool magicMissile = p.Def.Key == "PJ_MagicOrb";
                    float s = magicMissile ? 0.95f : p.Def.Key.StartsWith("PJ_SwordWave") ? 1.2f : 1f;
                    if (p.Src.Minion != null)
                        s *= 1.12f + 0.09f * (p.Src.Minion.Data.Star - 1);
                    // 승급한 양의 첫 공격 — 탄을 키우고 꼬리를 남겨 그 양에서 늑대까지 눈으로 이어지게
                    bool promotedShot = p.Src.Minion != null && !HighlightsSupport(p.Src.Minion.Tag) &&
                        p.Src.Minion.Slot >= 0 && p.Src.Minion.Slot < _slots.Length &&
                        _slots[p.Src.Minion.Slot].FirstAction == p.Src.Minion.Data;
                    Color bodyTint = promotedShot ? RoleColor(p.Src.Minion.Tag)
                        : magicMissile ? MagicMissileTint : Color.white;
                    if (promotedShot) s *= 1.45f;
                    float scale = s * p.Scale;
                    bool polished=Meta.Outgame.P?.ReduceBattleEffects!=true;
                    _shots.Draw(polished ? FlightId(p.Def.Key) : p.Def.Key, pos, Vector2.one * scale, angle, bodyTint);
                    float length = Mathf.Min(p.Traveled, Mathf.Clamp(p.Speed * 0.065f, 0.32f, 1.05f)
                        * scale * (promotedShot ? 1.65f : 1f));
                    float width = 1f;
                    Color wakeTint = promotedShot || magicMissile ? bodyTint : ShotTint(ShotAccent(p.Def.Key));
                    if(polished && !promotedShot)
                    {
                        wakeTint=p.Def.Key switch
                        {
                            "PJ_Arrow" or "PJ_CheerMushroom"=>new Color32(157,251,125,198),
                            "PJ_HeroSlash" or "PJ_SwordWavePierce" or "PJ_Hammer" or "PJ_PaladinDash"=>new Color32(255,207,90,203),
                            "PJ_Illusion" or "PJ_PoisonMushroom"=>new Color32(213,132,255,203),
                            "PJ_FrostShard" or "PJ_SwordWaveSkill" or "PJ_SwordWave"=>new Color32(117,224,255,207),
                            "PJ_SoulOrb"=>new Color32(68,255,201,220),_=>wakeTint
                        };
                    }
                    switch (p.Def.Key)
                    {
                        case "PJ_Arrow":
                            width = 0.46f;
                            length *= 0.78f;
                            break;
                        case "PJ_Bullet":
                            width = 0.38f;
                            break;
                        case "PJ_MagicOrb":
                            width = 0.72f;
                            break;
                        case "PJ_FrostShard":
                            width = 0.65f;
                            break;
                        case "PJ_SwordWave":
                        case "PJ_SwordWavePierce":
                        case "PJ_SwordWaveSkill":
                        case "PJ_HeroSlash":
                        case "PJ_Illusion":
                            length *= 0.65f;
                            wakeTint.a *= 0.65f;
                            break;
                    }
                    _shots.Draw("ShotWake", pos - dir * (length * 0.5f), new Vector2(scale * width, length / 0.64f),
                        heading, wakeTint);
                }
            }
            var reusable = _previousShots;
            _previousShots = _seenProj;
            _seenProj = reusable;
        }

        // ------------------------------------------------------------------ events → fx

        void HandleEvents()
        {
            if (W == null) return;
            foreach (var ev in W.Events)
            {
                if (_strikeWorld != W && ev.Kind == FxKind.Damage && ev.Source > 0 && ev.EntityId > 0)
                {
                    _strikeWorld = W;
                    FirstStrike?.Invoke();
                }
                ForgeEvent(ev);
                bool featured = ShowFirstAction(ev);
                switch (ev.Kind)
                {
                    case FxKind.Damage:
                        if (ev.Key == "spore")
                        {
                            if (featured) break;   // 첫 타격은 ShowFirstAction 이 이미 크게 그렸다
                            FloatText?.Invoke(ev.Pos, ev.Value.ToString(), ev.Crit ? new Color(1f, 0.85f, 0.2f) : new Color(0.85f, 0.57f, 0.98f), ev.Crit ? 14f : 10f);
                            break;
                        }
                        if (ev.Source > 0 && ev.Value > 0f && ev.Key != "burn" && Meta.Outgame.P?.ReduceBattleEffects != true &&
                            _enemies.TryGetValue(ev.EntityId, out var struck))
                        {
                            var away = (struck.E.Pos - ev.SrcPos).normalized;
                            struck.ImpactTime = _viewTime;
                            // 광역 치명타에서도 첫 접점 한 곳만 금빛으로 강조한다.
                            if (ev.Crit && !featured && _viewTime >= _nextCritCue)
                            {
                                _nextCritCue = _viewTime + 0.18f;
                                var contact = ev.Pos + Vector2.up * 0.45f;
                                var gold = new Color(1f, 0.79f, 0.24f);
                                _particles.Burst(BattleParticles.Shape.Spark, contact, away, gold, 6, 68f, 3.6f, 0.14f);
                                _shots.Play("Glow", contact, 0.16f, 0.76f, 0.12f, Vector2.zero, gold);
                            }
                            struck.ImpactOffset = away * (ev.Crit ? 0.46f : 0.30f) * (struck.E.IsBoss ? 0.55f : 1f);
                        }
                        if (featured) break;   // 큰 숫자 · 선 · 고리는 ShowFirstAction 이 그렸다
                        if (ev.Key == "hero") { Sound.Play("Hurt", 0.6f, 0.25f); Haptics.Light(); }
                        else if (ev.Key != "burn") Sound.Play(ev.Crit ? "Crit" : "Hit", ev.Crit ? 0.80f : 0.63f, ev.Crit ? 0.14f : 0.09f);
                        if (ev.Key == "hero") FloatText?.Invoke(ev.Pos+Vector2.right*.85f, "-" + ev.Value, new Color(1f, 0.35f, 0.3f), 15f);
                        else if (ev.Key == "burn") FloatText?.Invoke(ev.Pos, ev.Value.ToString(), new Color(1f, 0.6f, 0.2f), 10f);
                        else if (!ev.Crit && ev.EntityId > 0) NormalDamage?.Invoke(ev.EntityId, ev.Pos, Mathf.RoundToInt(ev.Value));
                        else FloatText?.Invoke(ev.Pos + new Vector2(UnityEngine.Random.Range(-0.2f, 0.2f), 0f), ev.Value.ToString(),
                            ev.Crit ? new Color(1f, 0.85f, 0.2f) : Color.white, ev.Crit ? 16f : 12f);
                        break;
                    case FxKind.Heal:
                        bool restored = _forge.Restore(ev, W.Hero.Pos);
                        if (featured) break;
                        if (ev.Key == "hero") FloatText?.Invoke(W.Hero.Pos+new Vector2(-.84f,1.35f), "+" + Mathf.RoundToInt(ev.Value), new Color(0.45f, 1f, 0.5f), 14f);
                        if (!restored) _shots.Play("PJ_Heal", ev.Pos + new Vector2(0f, 0.6f), 0.5f, 0.6f, 1f, new Vector2(0f, 1f));
                        break;
                    case FxKind.Repair:
                        if (ev.Source != 0) { _lastRepairAt = _viewTime; _lastRepairSrc = ev.Source; }
                        if (featured) break;
                        FloatText?.Invoke(ev.Pos + new Vector2(0.6f, 0.9f), "+" + Mathf.RoundToInt(ev.Value), new Color(0.45f, 1f, 0.5f), 11f);
                        if (ev.Key == "medic")
                            _shots.Play("PJ_Heal", ev.SrcPos + Vector2.up * 0.4f, 0.22f, 0.38f, 0.65f,
                                (ev.Pos - ev.SrcPos) / 0.22f, RoleColor("Medic"));
                        if (ev.Key != "medic") _shots.Play("PJ_Heal", ev.Pos + new Vector2(0f, 0.5f), 0.6f, 0.7f, 1.2f, new Vector2(0f, 0.8f));
                        else Spawn("Glow", ev.Pos + new Vector2(0f, 0.3f), 0.35f, 0.5f, 0.9f, Vector2.zero, new Color(0.5f, 1f, 0.6f, 0.8f));
                        break;
                    case FxKind.Hit:
                        HitFx(ev);
                        break;
                    case FxKind.Death:
                        Sound.Play("WolfDie", 0.50f, 0.28f, 0.035f);
                        Spawn("Glow", ev.Pos + new Vector2(0f, 0.5f), 0.3f, 0.5f, 1.6f, Vector2.zero, new Color(1f, 1f, 1f, 0.8f));
                        break;
                    case FxKind.Spawn:
                        if (!_eliteAnnounced && DB.Units.TryGetValue(ev.Key, out var incoming) && incoming.UnitType == "Elite")
                        {
                            _eliteAnnounced = true;
                            var entry = ev.Pos + Vector2.up * 0.8f;
                            Spawn("Icon:Star", entry, 0.46f, 0.7f, 0.25f, Vector2.up, WoollyDefense.UI.Pal.Gold);
                            FloatText?.Invoke(entry + Vector2.up, "정예 출현", WoollyDefense.UI.Pal.Gold, 13f);
                            Sound.Play("Bell", 0.65f);
                        }
                        break;
                    case FxKind.Portal:
                    {
                        var tint = ev.Value > 0f ? new Color(0.55f, 0.92f, 1f) : new Color(0.81f, 0.57f, 1f);
                        Spawn("Glow", ev.Pos + Vector2.up * 0.45f, 0.28f, 0.65f, 1.8f, Vector2.zero, tint);
                        PlayCast("ImpactArcane", ev.Pos + Vector2.up * 0.42f, 0.28f, 0.9f);
                        break;
                    }
                    case FxKind.BossAppear:
                        Sound.Play("BossRoar", 1f, 1f);
                        Haptics.Heavy();
                        ShakeCamera(0.16f, 0.5f);
                        BossAppear?.Invoke(ev.Key, DB.UnitName(ev.Key));
                        _shots.Play("PJ_Shockwave", ev.Pos + new Vector2(0f, 1f), 0.6f, 0.5f, 4f, Vector2.zero, new Color(0.8f, 0.4f, 1f, 0.8f));
                        break;
                    case FxKind.BarricadeBuilt:
                        Sound.Play("FenceHit", 0.8f);
                        PlayCast("ShieldBuild", ev.Pos + Vector2.up * 0.65f, 0.55f, 1.8f);
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.1f), "울타리 설치!", new Color(0.6f, 0.85f, 1f), 12f);
                        break;
                    case FxKind.BarricadeBroken:
                        WallBroken?.Invoke();
                        Sound.Play("FenceBreak", 1f, 0.3f);
                        Haptics.Heavy();
                        ShakeCamera(0.13f, 0.35f);
                        if (!_forge.Cue("break",ev.Pos,ev.EntityId==0?1.06f:.89f,"wall.break"))
                        for (int i = 0; i < 6; i++)
                            Spawn("Icon:Fence", ev.Pos + new Vector2(UnityEngine.Random.Range(-1f, 1f), 0.3f), 0.6f, 0.4f, 0.1f,
                                new Vector2(UnityEngine.Random.Range(-2f, 2f), UnityEngine.Random.Range(1f, 3f)));
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 2.94f), "울타리가 무너졌다!", new Color(1f, 0.45f, 0.4f), 13f);
                        // 마지막 울타리까지 무너지면 늑대가 대장을 직접 문다 — 피해가 커진다는 것을 한 번 알려 준다
                        bool anyStanding = false;
                        foreach (var b in W.Barricades) if (b.Alive) { anyStanding = true; break; }
                        if (!anyStanding && W.FenceDownHeroDamage > 1.001f)
                            FloatText?.Invoke(ev.Pos + new Vector2(0f, 3.86f), $"대장이 받는 피해 ×{W.FenceDownHeroDamage:0.#}", new Color(1f, 0.45f, 0.4f), 13f);
                        break;
                    case FxKind.CastWarning:
                        FloatText?.Invoke(ev.Pos + Vector2.up * 1.6f, ev.Key, new Color(1f, 0.77f, 0.25f), 13f);
                        _shots.Play("PJ_Shockwave", ev.Pos, 0.65f, 0.45f, 2f, Vector2.zero, new Color(1f, 0.65f, 0.2f, 0.8f));
                        break;
                    case FxKind.SlotReleased:
                        FloatText?.Invoke(ev.Pos + Vector2.up, "봉쇄 해제", Color.green, 12f);
                        break;
                    case FxKind.SlotBlocked:
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.6f), "칸 봉쇄!", new Color(0.8f, 0.55f, 1f), 12f);
                        break;
                    case FxKind.Roar:
                        Sound.Play("BossRoar", 0.8f, 0.8f);
                        ShakeCamera(0.1f, 0.4f);
                        _shots.Play("PJ_Shockwave", ev.Pos + new Vector2(0f, 1.2f), 0.6f, 1f, 7f, Vector2.zero, new Color(1f, 0.4f, 0.35f, 0.7f));
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 2.8f), "포효!", new Color(1f, 0.45f, 0.4f), 15f);
                        break;
                    case FxKind.Summon:
                        Sound.Play("WolfCall", 0.72f, 0.35f);
                        _shots.Play("PJ_Shockwave", ev.Pos + new Vector2(0f, 0.5f), 0.5f, 0.5f, 3f, Vector2.zero, new Color(0.5f, 0.3f, 0.7f, 0.8f));
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 2.8f), "무리 소환!", new Color(0.8f, 0.55f, 1f), 13f);
                        break;
                    case FxKind.Text:
                        _shots.Play("SelectRing", ev.Pos, 0.4f, 0.5f, 1.7f, Vector2.zero, new Color(0.5f, 0.9f, 1f));
                        FloatText?.Invoke(ev.Pos + Vector2.up, $"{ev.Key} 차단! ({(int)ev.Value}회 남음)", new Color(0.6f, 0.95f, 1f), 13f);
                        break;
                    case FxKind.Shockwave:
                        _shots.Play("PJ_Shockwave", ev.Pos, 0.4f, 0.3f, Mathf.Max(1f, ev.Radius * 2f), Vector2.zero,
                            ev.Key == "PJ_Ice" ? new Color(0.4f, 0.9f, 1f, 0.95f) : new Color(1f, 1f, 1f, 0.9f));
                        break;
                    case FxKind.Explosion:
                        PlayWeaponImpact(ev.Key, area: true);
                        if (_forge.Area(ev)) break;
                        _shots.Play("PJ_Shockwave", ev.Pos, 0.34f, 0.3f, Mathf.Max(0.8f, ev.Radius * 2f),
                            Vector2.zero, new Color32(229, 195, 155, 172));
                        if (ev.Key != "PJ_Shockwave")
                            _shots.Play(ev.Key == "PJ_Lightning" ? "PJ_SmallBlast" : "PJ_Explosion",
                                ev.Pos + Vector2.up * 0.24f, 0.20f, 0.24f, Mathf.Clamp(ev.Radius, 0.65f, 1.25f), Vector2.zero);
                        break;
                    case FxKind.Coin:
                        if (CoinGained == null) Sound.Play("Coin", 0.7f, 0.15f);
                        FloatText?.Invoke(ev.Pos, "양털 +" + ev.Value, new Color(1f, 0.85f, 0.3f), 13f);
                        CoinGained?.Invoke(ev.Pos, Mathf.RoundToInt(ev.Value));
                        break;
                    case FxKind.SkillProc:
                        ShowSkillProc(ev);
                        break;
                    case FxKind.MultiHit:
                        ShowMultiHit(ev);
                        break;
                    case FxKind.FinalKill:
                        ShowFinalKill(ev);
                        break;
                    case FxKind.MinionSkill:
                        PlayMinionSkill(ev);
                        break;
                    case FxKind.Ice:
                        if (_forge.Area(ev)) break;
                        _particles.Burst(BattleParticles.Shape.Shard, ev.Pos + Vector2.up * 0.18f,
                            Vector2.up, Color.white, 5, 115f, 3.2f, 0.22f);
                        break;
                    case FxKind.Ability:
                        if (ev.Key == "CheerLanded")
                        {
                            _shots.Play("Glow", ev.Pos, 0.3f, 0.5f, 1f, Vector2.up * 0.3f,
                                new Color(0.60f, 0.94f, 0.32f, 0.8f));
                            break;
                        }
                        Sound.Play("HeroAbility", 0.88f, 0.18f, 0.015f);
                        if (ev.Key == "SoulCall")
                            _shots.Play("PJ_SoulOrb", ev.Pos + Vector2.up * 0.35f, 0.3f, 0.85f, 0.2f, Vector2.up * 0.4f);
                        if (ev.Key == "BarricadeRepair" && W.Barricades.Count > 0)
                            PlayCast("CarpenterRepair", W.Barricades[0].Pos + Vector2.up * 0.7f, 0.55f, 1.6f);
                        break;
                }
            }
            W.Events.Clear();
        }

        void PlayCast(string key, Vector2 pos, float duration, float scale)
        {
            _shots.Cast(key, pos, duration, scale, Vector2.zero);
        }

        void PlayMinionSkill(BattleEvent ev)
        {
            var pos = ev.Pos + Vector2.up * 0.65f;
            var direction = (ev.SrcPos - ev.Pos).normalized;
            if (ev.EntityId >= 0 && ev.EntityId < _slots.Length && Mathf.Abs(direction.x) > 0.02f)
            {
                var slot = _slots[ev.EntityId];
                slot.HasAim = true;
                slot.AimLeft = direction.x > 0f;
            }
            string sprite;
            switch (ev.Key)
            {
                case "Sword": sprite = "PJ_SwordWave"; break;
                case "Bow": sprite = "PJ_Arrow"; break;
                case "Gun": sprite = "PJ_SmallBlast"; break;
                case "Medic": sprite = "PJ_Heal"; break;
                case "Mage": sprite = "PJ_MagicOrb"; break;
                default:
                    PlayCast(ev.Key, pos, 0.32f, 1.15f);
                    return;
            }
            bool magicMissile = ev.Key == "Mage";
            float angle = ev.Key == "Bow" || ev.Key == "Sword" || magicMissile
                ? Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f : 0f;
            _shots.Play(sprite, pos, 0.26f, 0.4f, 0.75f, direction * 0.8f,
                magicMissile ? MagicMissileTint : Color.white, angle);
        }

        static void PlayWeaponImpact(string projectile, bool area = false)
        {
            // Hit and Explosion can describe the same contact; both share the cue's cooldown.
            switch (projectile)
            {
                case "PJ_HeroSlash": case "PJ_SwordWave": case "PJ_SwordWaveSkill":
                case "PJ_SwordWavePierce": case "PJ_PaladinDash": case "PJ_BloodDagger":
                    Sound.Play("Slash", 0.57f, 0.18f, 0.035f); break;
                case "PJ_MagicOrb": case "PJ_Illusion": case "PJ_SoulOrb": case "PJ_PrismBeam":
                    Sound.Play("Arcane", 0.61f, 0.22f); break;
                case "PJ_FrostShard": case "PJ_Ice":
                    Sound.Play("Ice", 0.55f, 0.23f); break;
                case "PJ_Lightning":
                    Sound.Play("Zap", 0.63f, 0.21f); break;
                case "PJ_Explosion": case "PJ_SmallBlast": case "PJ_Meteor": case "PJ_Shockwave":
                    Sound.Play("Boom", 0.65f, 0.25f); break;
                case "PJ_Hammer": case "PJ_ShieldBash":
                    Sound.Play("FenceHit", 0.64f, 0.17f); break;
                default:
                    if (area) Sound.Play("Boom", 0.50f, 0.25f);
                    break;
            }
        }

        void HitFx(BattleEvent ev)
        {
            PlayWeaponImpact(ev.Key);
            string role=ev.SourceSlot>=0 && ev.SourceSlot<_slots.Length ? S.Board.Slots[ev.SourceSlot]?.Type.SkillTag : null;
            if (_forge.Contact(ev,role))
            {
                ForgeBeam(ev);
                if (ev.Key == "PJ_HeroSlash") FloatText?.Invoke(ev.Pos + Vector2.up * 1.9f, "강타!", new Color(1f,.85f,.3f), 14f);
                return;
            }
            var contact = ev.Pos + Vector2.up * 0.35f;
            var incoming = (ev.Pos - ev.SrcPos).normalized;
            if (ev.Key == "PJ_Arrow")
            {
                _particles.Burst(BattleParticles.Shape.Spark, contact - incoming * 0.18f,
                    -incoming, new Color32(241, 221, 183, 255), 3, 42f, 2.7f, 0.10f);
                return;
            }
            switch (ShotAccent(ev.Key))
            {
                case "ImpactSpark":
                    _particles.Burst(BattleParticles.Shape.Spark, contact, incoming, ShotTint("ImpactSpark"),
                        7, 66f, 4.2f, 0.14f);
                    break;
                case "ImpactCrystal":
                    _particles.Burst(BattleParticles.Shape.Shard, contact + incoming * 0.22f, incoming, Color.white,
                        5, 80f, 3.6f, 0.24f);
                    break;
                case "ImpactArcane":
                    _particles.Burst(BattleParticles.Shape.Mote, contact, Vector2.up, ShotTint("ImpactArcane"),
                        8, 180f, 2.3f, 0.19f);
                    break;
                default:
                    if (ev.Key != "PJ_Heal")
                        _particles.Burst(BattleParticles.Shape.Spark, contact, incoming, ShotTint("ImpactSteel"),
                            4, 58f, 2.8f, 0.11f);
                    break;
            }
            switch (ev.Key)
            {
                case "PJ_Heal":
                    _shots.Play(ev.Key, contact, 0.38f, 0.55f, 1f, Vector2.up);
                    break;
                case "PJ_BloodDagger":
                    _shots.Play("PJ_BloodDagger", ev.Pos + Vector2.up * 0.45f, 0.16f, 0.8f, 1.3f, Vector2.zero);
                    break;
                case "PJ_PrismBeam":
                    SpawnLine(ev.SrcPos, ev.Pos, new Color(0.58f, 0.84f, 1f), 0.24f, 0.16f);
                    SpawnLine(ev.SrcPos, ev.Pos, Color.white, 0.14f, 0.06f);
                    _shots.Play(ev.Key, ev.Pos, 0.22f, 0.8f, 0.2f, Vector2.zero);
                    break;
                case "PJ_Lightning":
                {
                    _shots.Play("PJ_Lightning", ev.Pos + Vector2.up * 0.8f, 0.25f, 1.15f, 1f, Vector2.zero);
                    Spawn("Hit", ev.Pos + new Vector2(0f, 0.3f), 0.2f, 0.4f, 0.9f, Vector2.zero, new Color(1f, 1f, 0.5f));
                    break;
                }
                case "PJ_Ice":
                    _shots.Play("PJ_Ice", ev.Pos + Vector2.up * 0.14f, 0.35f, 0.42f, 0.65f,
                        Vector2.zero, new Color(1f, 1f, 1f, 0.78f));
                    break;
                case "PJ_Explosion":
                case "PJ_SmallBlast":
                    _shots.Play(ev.Key, ev.Pos + Vector2.up * 0.24f, 0.2f, 0.3f, Mathf.Clamp(ev.Radius + 0.6f, 0.8f, 1.25f), Vector2.zero);
                    break;
                case "PJ_Shockwave":
                    _shots.Play("PJ_Shockwave", ev.Pos + new Vector2(0f, 0.2f), 0.35f, 0.3f, 2.2f, Vector2.zero);
                    break;
                case "PJ_HeroSlash":
                    if (ev.Value > 1.5f)
                    {
                        PlayCast("CaptainSlash", ev.Pos + Vector2.up * 0.65f, 0.36f, ev.Value);
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.9f), "강타!", new Color(1f, 0.85f, 0.3f), 14f);
                    }
                    else Spawn("Hit", ev.Pos + new Vector2(0f, 0.4f), 0.15f, 0.3f, 0.6f, Vector2.zero);
                    break;
                case "PJ_FrostShard":
                    break; // 파편이 접촉점 밖으로 흐르는 것만 보여 준다.
                case "PJ_Bullet":
                case "PJ_Hammer":
                case "PJ_SoulOrb":
                case "PJ_SwordWave":
                case "PJ_SwordWavePierce":
                case "PJ_SwordWaveSkill":
                case "PJ_MagicOrb":
                {
                    var direction = (ev.Pos - ev.SrcPos).normalized;
                    float size = Mathf.Clamp(Mathf.Max(ev.Value, ev.Radius * 1.5f), 0.95f, 2.4f);
                    _shots.Cast(ShotAccent(ev.Key), ev.Pos + Vector2.up * 0.35f, 0.24f,
                        size, direction * 0.55f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);
                    break;
                }
                case "PJ_ShieldBash":
                    _shots.Play("PJ_ShieldBash", ev.Pos + new Vector2(0f, 0.4f), 0.2f, 0.4f, 0.9f, Vector2.zero);
                    break;
                default:
                    Spawn("Hit", ev.Pos + new Vector2(0f, 0.4f), 0.15f, 0.3f, 0.6f, Vector2.zero);
                    break;
            }
        }

        void Spawn(string key, Vector2 pos, float dur, float s0, float s1, Vector2 vel, Color? color = null)
        {
            if (key.StartsWith("Icon:")) SpawnSprite(SpriteLib.FieldIcon(key.Substring(5)), pos, dur, s0, s1, vel, color);
            else _shots.Play(key, pos, dur, s0, s1, vel, color);
        }

        SpriteRenderer SpawnSprite(Sprite sprite, Vector2 pos, float dur, float s0, float s1, Vector2 vel, Color? color = null, bool gravity = true, float delay = 0f)
        {
            var sr = Rent(sprite, SortFx + 1);
            sr.transform.position = pos;
            var c = color ?? Color.white;
            sr.color = delay > 0f ? Color.clear : c;
            _fx.Add(new FxV { Sr = sr, Life = -delay, Dur = dur, Scale0 = Vector3.one * s0, Scale1 = Vector3.one * s1, C0 = c, Vel = vel, Gravity = gravity });
            sr.transform.localScale = Vector3.one * s0;
            return sr;
        }

        /// <summary>출현 직전 경고 — 길 입구에 빨간 화살표 (전투 기획서 p.04).</summary>
        SpriteRenderer _eventProp;

        public void SetEventProp(string icon)
        {
            if (icon == null)
            {
                if (_eventProp != null) _eventProp.enabled = false;
                return;
            }
            if (_eventProp == null) _eventProp = MakeSr("EventProp", null, SortFx - 1);
            _eventProp.sprite = SpriteLib.FieldIcon(icon);
            _eventProp.enabled = true;
            _eventProp.transform.position = S.Map.Eval(0.9f) + Vector2.up * 0.65f;
            _eventProp.transform.localScale = Vector3.one * 1.25f;
        }

        public void OpenEventChest()
        {
            if (_eventProp == null) return;
            Vector2 pos = _eventProp.transform.position;
            SetEventProp(null);
            _forge.Cue("coin",pos,.86f,"chest");
            SpawnSprite(SpriteLib.FieldIcon("ChestOpen"), pos, 0.38f, 1.25f, 1.55f, Vector2.up * 0.3f, Color.white, false);
            for (int i = -2; i <= 2; i++)
                Spawn("Icon:Star", pos, 0.42f, 0.35f, 0.12f, new Vector2(i, 2f - Mathf.Abs(i) * 0.2f), WoollyDefense.UI.Pal.Gold);
        }

        public void PulseFence(bool repair)
        {
            _forge.Cue(repair?"mend":"chipwood",S.Map.Barricade,.91f,"wall.event");
            Vector2 pos = S.Map.Barricade + Vector2.up * 0.65f;
            _shots.Play("Glow", pos, 0.36f, 0.6f, 1.4f, Vector2.zero,
                repair ? new Color32(163, 194, 143, 255) : new Color32(220, 140, 125, 255));
        }

        /// <summary>
        /// 전투 카메라 흔들림 (보스 등장 · 울타리 붕괴 · 포효). '전투 효과 줄이기'면 흔들지 않는다.
        /// 배치가 카메라 위치를 다시 잡아도 어긋나지 않게, 더한 만큼만 빼면서 흔든다 (UIK.Shake 와 같은 방식).
        /// </summary>
        public static void ShakeCamera(float amp, float dur)
        {
            if (Meta.Outgame.P?.ReduceBattleEffects == true || dur <= 0f) return;
            var cam = GameRoot.I != null ? GameRoot.I.Cam : null;
            if (cam == null) return;
            Vector3 shift = Vector3.zero;
            float seed = UnityEngine.Random.value * 10f;
            PrimeTween.Tween.Custom(cam.transform, 0f, dur, dur, (t, e) =>
            {
                float k = e >= dur ? 0f : 1f - e / dur;
                var next = new Vector3(Mathf.Sin((e + seed) * 63f), Mathf.Sin((e + seed) * 47f + 1.3f) * 0.7f, 0f) * (amp * k * k);
                t.position += next - shift;
                shift = next;
            }, PrimeTween.Ease.Linear, useUnscaledTime: true);
        }

        public void WarnApproach(string bossKey)
        {
            ShowWolfTracks(S.Map);
            if (S.Map.HasAlternatePath) ShowWolfTracks(S.Map.Route(true));
            if (bossKey != null)
                SpawnSprite(SpriteLib.Unit(bossKey), S.Map.Eval(0.65f), 0.8f, 1.45f, 1.5f, Vector2.zero,
                    new Color(0.17f, 0.1f, 0.18f), false);
        }

        void ShowWolfTracks(BattleMapInfo route)
        {
            for (int i = 0; i < 3; i++)
            {
                Vector2 pos = route.Eval(0.2f + 0.42f * i) + Vector2.right * (i % 2 == 0 ? 0.1f : -0.1f);
                SpawnSprite(SpriteLib.FieldIcon("WolfPrint"), pos, 0.48f, 0.28f, 0.32f, Vector2.zero,
                    new Color(0.26f, 0.17f, 0.13f), false, i * 0.07f);
            }
        }

        void WarnSpawn()
        {
            WarnEntrance(S.Map);
            if (S.Map.HasAlternatePath) WarnEntrance(S.Map.Route(true));
        }

        void WarnEntrance(BattleMapInfo map)
        {
            var dir = map.Tangent(0f);
            var pos = map.Eval(0.35f) + new Vector2(0f, 0.45f);
            for (int i = 0; i < 2; i++)
            {
                var a = SpawnSprite(SpriteLib.FieldIcon("ArrowDown"), pos + dir * (0.45f * i), 0.9f, 0.42f, 0.55f, dir * 0.35f, new Color(1f, 0.25f, 0.2f, 1f - i * 0.35f), false);
                a.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg + 90f);
                a.sortingOrder = SortFx + 5;
            }
        }

        void UpdateFx(float dt)
        {
            for (int i = _fx.Count - 1; i >= 0; i--)
            {
                var f = _fx[i];
                f.Life += dt;
                if (f.Life < 0f) continue;
                float k = Mathf.Clamp01(f.Life / f.Dur);
                f.Sr.transform.localScale = Vector3.Lerp(f.Scale0, f.Scale1, 1f - (1f - k) * (1f - k));
                f.Sr.transform.position += (Vector3)(f.Vel * dt);
                if (f.Gravity && f.Vel.y > 1f) f.Vel.y -= 9f * dt;
                f.Sr.color = new Color(f.C0.r, f.C0.g, f.C0.b, f.C0.a * (k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f));
                if (k >= 1f)
                {
                    Return(f.Sr);
                    _fx.RemoveAt(i);
                }
            }
        }

        // ------------------------------------------------------------------ 연출 호출 (InGameScreen)

        /// <summary>머지 연출 — 재료 양들이 빛나며 결과 칸으로 모인 뒤 하얀 빛 + MERGE! (컨셉 기획서 p.25).</summary>
        readonly HashSet<string> _firstSkills = new HashSet<string>();
        readonly Queue<MergeInfo> _merges = new Queue<MergeInfo>();
        float _mergeTime;

        public void PlayMerge(MergeInfo mi)
        {
            if (mi.Result == null || mi.ResultSlot < 0 || mi.ResultSlot >= _slots.Length) return;
            // 재료가 도착할 때까지 결과 칸은 예전 성급으로 보인다 (연쇄 머지면 한 단계씩)
            var sv = _slots[mi.ResultSlot];
            sv.HoldStar = sv.HoldStar > 0 ? Mathf.Max(1, sv.HoldStar - 1) : Mathf.Max(1, mi.Result.Star - 1);
            _merges.Enqueue(mi);
            Trace?.Invoke($"합성 시작 (칸 {mi.ResultSlot} · ★{sv.HoldStar} 보임)");
            if (_merges.Count == 1) StartMerge(mi);
        }

        /// <summary>합성 재료가 결과 칸에 도착한 프레임 — 착지 · 성급 변화 · 효과음 · 진동을 한꺼번에.</summary>
        void LandMerge(MergeInfo mi)
        {
            var sv = _slots[mi.ResultSlot];
            int from = sv.HoldStar > 0 ? sv.HoldStar : Mathf.Max(1, mi.Result.Star - 1);
            int to = Mathf.Min(from + 1, mi.Result.Star);
            bool more = false;
            foreach (var q in _merges) if (q.ResultSlot == mi.ResultSlot) more = true;
            sv.HoldStar = more ? to : 0;
            ShowPromotion(mi.ResultSlot, mi.Result, from, to);
        }

        /// <summary>지금 화면에 보이는 성급 (합성 재료가 날아오는 중이면 예전 성급) — 발판 색에 적용.</summary>
        public int ShownStar(int slot)
        {
            var m = slot >= 0 && slot < _slots.Length ? S.Board.Slots[slot] : null;
            if (m == null) return 0;
            return _slots[slot].HoldStar > 0 ? _slots[slot].HoldStar : m.Star;
        }

        void AdvanceMerges(float dt)
        {
            if (_merges.Count == 0 || dt <= 0f) return;
            _mergeTime -= dt;
            if (_mergeTime > 0f) return;
            var mi = _merges.Dequeue();
            LandMerge(mi);
            if (_merges.Count > 0) StartMerge(_merges.Peek());
        }

        void StartMerge(MergeInfo mi)
        {
            _mergeTime = 0.32f;
            if (mi.FromSlots != null && mi.Result != null && mi.ResultSlot >= 0 && mi.ResultSlot < _slots.Length)
            {
                var target = _slots[mi.ResultSlot].Feet;
                var sprite = SpriteLib.UnitPose(mi.Result.UnitKey, SpriteLib.Pose.Idle, 0f);
                float sc = MinionScale(mi.Result);
                var offset = MinionFootOffset(mi.Result.UnitKey);
                const float dur = 0.32f;
                foreach (var from in mi.FromSlots)
                {
                    if (from == mi.ResultSlot || from < 0 || from >= _slots.Length) continue;
                    var source = _slots[from];
                    bool flip = source.Minion.flipX;
                    var delta = ScaledOffset(offset, flip, Vector3.one * sc);
                    var start = source.Feet + delta;
                    const float shrink = 0.45f;
                    var end = target + delta * shrink;
                    var g = SpawnSprite(sprite, start, dur, sc, sc * shrink, (end - start) / dur, new Color(1f, 1f, 0.75f, 0.95f), false);
                    g.flipX = flip;
                    g.sortingOrder = SortFx - 2;
                    _shots.Play("Glow", source.Center, 0.3f, 1.4f, 0.4f, Vector2.zero, new Color(1f, 1f, 0.6f, 0.8f));
                }
            }

        }

        public void ShowPromotion(int slot, RunMinion result) => ShowPromotion(slot, result, Mathf.Max(1, result.Star - 1), result.Star);

        void ShowPromotion(int slot, RunMinion result, int fromStar, int toStar)
        {
            if (slot < 0 || slot >= _slots.Length) return;
            var sv = _slots[slot];
            Trace?.Invoke($"합성 도착 · 착지 · ★{fromStar}→★{toStar} · 효과음");
            if (S.Board.Slots[slot] == result) sv.FirstAction = result;
            _forge.Cue("crown",sv.Pos,.94f,"promotion");
            Sound.Play("Merge");
            _particles.Burst(BattleParticles.Shape.Spark, sv.Pos + Vector2.up * 0.65f, Vector2.up,
                new Color(1f, 0.76f, 0.24f), Mathf.Min(8 + toStar * 2, 20), 155f, 4f, 0.17f);
            Haptics.Medium();
            sv.Landing = 0.28f;
            sv.Squash = SquashTime;
            sv.MergeFlash = 0.6f;
            sv.Pop = 0.35f;
            // 오른 성급만큼 별이 머리 위로 튀어 오른다 (몇 성이 됐는지 한눈에)
            if (Meta.Outgame.P?.ReduceBattleEffects != true)
                for (int i = 0; i < toStar; i++)
                {
                    float spread = toStar <= 1 ? 0f : (i / (float)(toStar - 1) - 0.5f) * 2.2f;
                    var star = SpawnSprite(SpriteLib.FieldIcon("Star"), sv.Pos + Vector2.up * 1.1f, 0.62f, 0.2f, 0.42f,
                        new Vector2(spread, 3.2f - Mathf.Abs(spread) * 0.4f), new Color(1f, 0.9f, 0.35f), true, 0.12f + i * 0.04f);
                    star.sortingOrder = SortFx + 6;
                }
            _shots.Play("PJ_ShieldBash", sv.Pos + new Vector2(0f, 0.6f), 0.45f, 0.4f, 2.6f, Vector2.zero, new Color(1f, 1f, 0.8f));
            _shots.Play("SelectRing", sv.Center, 0.52f, 0.5f, 1.35f, Vector2.zero,
                RoleColor(result.Type.SkillTag), delay: 0.10f);
            FloatText?.Invoke(sv.Pos + new Vector2(0f, 1.9f), $"★{fromStar} → ★{toStar}", new Color(1f, 0.9f, 0.35f), 16f);
        }

        public void PlaySummon(int slot)
        {
            if (slot < 0 || slot >= _slots.Length) return;
            var sv = _slots[slot];
            sv.Pop = 0.35f;
            var unit = S.Board.Slots[slot];
            if (unit == null) return;
            sv.Landing = 0.28f;
            sv.Squash = SquashTime;
            SyncSlot(slot, 0f);
            _forge.Cue("call",sv.Pos,.91f,"summon");
            _particles.Burst(BattleParticles.Shape.Mote, sv.Pos + Vector2.up * 0.2f, Vector2.up,
                RoleColor(unit.Type.SkillTag), 8, 62f, 2.7f, 0.16f);
            FloatText?.Invoke(sv.Pos + Vector2.up * 1.7f, unit.Name, RoleColor(unit.Type.SkillTag), 13f);
            sv.MergeFlash = 0.4f;
            Spawn("Glow", sv.Pos + new Vector2(0f, 0.6f), 0.5f, 0.5f, 2.2f, Vector2.zero, new Color(1f, 1f, 0.7f, 0.9f));
        }

        /// <summary>
        /// 미니언 역할 색 — 이름표 · 발사 섬광 · 첫 행동 강조 · 기술 이름이 이 색을 써서 '누가 했는지'를 잇는다.
        /// 근접(울타리 앞)은 따뜻한 색, 원거리 물리는 초록 계열, 마법은 보라 · 파랑 계열, 회복 · 지원은 민트 · 분홍 · 흰색 계열.
        /// </summary>
        static Color RoleColor(string tag)
        {
            switch (tag)
            {
                // 근접
                case "SwordLam": return new Color32(234, 209, 147, 255);
                case "MeeLam": return new Color32(222, 185, 149, 255);
                case "DancerLam": return new Color32(232, 165, 172, 255);
                case "TankLam": return new Color32(166, 193, 213, 255);
                case "BoomLam": return new Color32(233, 161, 113, 255);
                case "DarkLam": return new Color32(201, 167, 200, 255);
                case "ShadowLam": return new Color32(184, 173, 197, 255);
                case "PaladinLam": return new Color32(242, 219, 161, 255);
                // 원거리 물리
                case "BowLam": return new Color32(177, 198, 141, 255);
                case "WindLam": return new Color32(165, 200, 176, 255);
                case "SlingLam": return new Color32(208, 203, 142, 255);
                case "DeliveryLam": return new Color32(228, 188, 128, 255);
                case "Gun": return new Color32(233, 178, 124, 255);
                // 마법
                case "WizLam": return new Color32(204, 182, 209, 255);
                case "RobeLam": return new Color32(175, 187, 214, 255);
                case "WitchLam": return new Color32(196, 160, 192, 255);
                case "ArcLam": return new Color32(172, 210, 216, 255);
                case "GoddessLam": return new Color32(239, 219, 219, 255);
                // 회복 · 지원
                case "MedicLam": return new Color32(167, 203, 176, 255);
                case "AngelLam": return new Color32(235, 234, 212, 255);
                case "IdolLam": return new Color32(232, 179, 196, 255);
                default: return new Color(1f, 0.89f, 0.55f);
            }
        }

        /// <summary>
        /// 첫 행동 강조 — (1) 승급한 양의 첫 유효 공격 · 수리 한 번, (2) 웨이브마다 첫 유효 타격 한 번 (선제 타격).
        /// 그 양(영웅)에서 맞은 늑대(울타리)까지 빛줄기를 잇고, 대상에 고리, 큰 숫자, 주인 위에 이름을 띄운다.
        /// 피해 · 발동은 시뮬레이션 그대로이고 여기서는 보여 주기만 한다. 숫자를 직접 그렸으면 true.
        /// </summary>
        static bool HighlightsSupport(string tag) =>
            tag == "MedicLam" || tag == "DancerLam" || tag == "IdolLam";

        public System.Action FirstStrike;
        BattleWorld _strikeWorld;
        float _nextCritCue;
        bool ShowFirstAction(BattleEvent ev)
        {
            bool rally = ev.Kind == FxKind.SkillProc && ev.Key == "PS_IdolLam1";
            if ((!rally && ev.Value <= 0f) || ev.Source == 0) return false;
            bool damage = ev.Kind == FxKind.Damage && ev.EntityId > 0;
            bool repair = ev.Kind == FxKind.Repair;
            bool heal = ev.Kind == FxKind.Heal && ev.Key == "hero";
            if (!damage && !repair && !heal && !rally) return false;
            int slot = ev.SourceSlot;
            var sv = slot >= 0 && slot < _slots.Length ? _slots[slot] : null;
            var unit = sv != null ? S.Board.Slots[slot] : null;
            bool promoted = unit != null && sv.FirstAction == unit && sv.HoldStar == 0;
            if (unit != null && HighlightsSupport(unit.Type.SkillTag) && !heal && !rally) promoted = false;
            bool opener = damage && !_firstHitShown && W != null;
            if (!promoted && !opener) return false;
            if (opener) _firstHitShown = true;
            if (promoted) sv.FirstAction = null;

            var color = unit != null ? RoleColor(unit.Type.SkillTag) : new Color(1f, 0.92f, 0.6f);
            var from = sv != null ? sv.Pos + Vector2.up * 0.7f : ev.SrcPos;
            // Damage 위치는 늑대 머리 위 1m — 고리는 몸통에
            var to = damage ? ev.Pos - new Vector2(0f, 0.55f) : ev.Pos + new Vector2(0f, 0.45f);
            if (heal || rally) to = W.Hero.Pos + Vector2.up * 0.65f;
            if (promoted && rally)
            {
                foreach (var ally in W.Minions)
                    _shots.Play("SelectRing", ally.Pos, 0.32f, 0.4f, 1.05f,
                        Vector2.zero, color, delay: 0.16f);
            }
            bool roleEffect = promoted && PlayPromotedImpact(unit.Type.SkillTag, from, to, color);
            if (opener && !promoted && unit?.Type.SkillTag == "BowLam")
            {
                var direction = (to - from).normalized;
                SpawnLine(to - direction * 0.72f, to, color, 0.18f, 0.07f);
                _shots.Play("SelectRing", sv.Pos, 0.24f, 0.55f, 0.98f, Vector2.zero, color);
                Spawn("Hit", to, 0.18f, 0.5f, 1.15f, Vector2.zero, color);
            }
            else if (!roleEffect)
            {
                SpawnLine(from, to, color, promoted ? 0.5f : 0.38f, promoted ? 0.13f : 0.09f);
                _shots.Play("Glow", from, 0.16f, 0.5f, 0.25f, (to - from) / 0.16f, color);
                _shots.Play("SelectRing", to + new Vector2(0f, -0.1f), 0.42f, 0.55f, promoted ? 1.7f : 1.35f, Vector2.zero, color);
                Spawn("Hit", to + new Vector2(0f, 0.2f), 0.22f, 0.5f, promoted ? 1.5f : 1.15f, Vector2.zero, color);
            }
            if (sv != null) sv.MergeFlash = Mathf.Max(sv.MergeFlash, 0.45f);
            else Spawn("Glow", S.Map.Hero + new Vector2(0f, 0.9f), 0.3f, 0.6f, 1.8f, Vector2.zero, new Color(1f, 0.95f, 0.6f, 0.8f));

            string who = unit != null ? (promoted ? $"★{unit.Star} {unit.Name}" : unit.Name) : SourceName(ev.Source) ?? "영웅";
            string label = promoted ? (rally ? $"{who} 응원!" : heal ? $"{who} 치유!" : repair ? $"{who} 수리!" : $"{who}!") : $"{who} 선제 타격!";
            FloatText?.Invoke(from + Vector2.up * 1.2f, label, color, promoted ? 16f : 14.5f);
            if (damage) FloatText?.Invoke(ev.Pos, Mathf.RoundToInt(ev.Value) + (ev.Crit ? "!" : ""), promoted ? new Color(1f, 0.85f, 0.3f) : Color.white, promoted ? 19f : 15f);
            else if (!rally) FloatText?.Invoke(ev.Pos + new Vector2(0.6f, 0.9f), "+" + Mathf.RoundToInt(ev.Value), new Color(0.45f, 1f, 0.5f), promoted ? 16f : 12f);
            Sound.Play(promoted ? (repair || heal ? "Heal" : "Spotlight") : ev.Crit ? "Crit" : "Hit",
                promoted ? 0.75f : 0.72f, 0.1f);
            if (promoted) Haptics.Light();
            Trace?.Invoke(promoted ? $"승급 첫 행동 강조 ({who} → {(damage ? "늑대" : "울타리")})" : $"선제 타격 강조 ({who})");
            return true;
        }

        bool PlayPromotedImpact(string tag, Vector2 from, Vector2 to, Color tint)
        {
            float angle = Mathf.Atan2(to.y - from.y, to.x - from.x) * Mathf.Rad2Deg;
            string impact;
            switch (tag)
            {
                case "BowLam": case "WindLam": case "SlingLam": impact = "ImpactSteel"; break;
                case "Gun": case "DeliveryLam": case "BoomLam": impact = "ImpactSpark"; break;
                case "RobeLam": case "GoddessLam": impact = "ImpactCrystal"; break;
                case "WizLam": case "WitchLam": case "AngelLam": case "ArcLam": impact = "ImpactArcane"; break;
                case "ShadowLam": case "TankLam": case "MeeLam": case "DarkLam": case "PaladinLam":
                    impact = tag; break;
                case "SwordLam": case "MedicLam": case "DancerLam": case "IdolLam": impact = null; break;
                default: return false;
            }
            if (impact != null)
            {
                var direction = (to - from).normalized;
                float length = tag == "WindLam" ? 1.25f : 0.8f;
                SpawnLine(to - direction * length, to, tint, 0.18f, tag == "BowLam" ? 0.055f : 0.085f);
                if (tag != "Gun") PlayCast(tag, from, 0.21f, 0.85f);
                else _shots.Play("Glow", from, 0.12f, 0.60f, 0.2f, Vector2.zero, tint);
                PlayCast(impact, to, 0.27f, 1.35f);
                return true;
            }
            bool healing = HighlightsSupport(tag);
            PlayCast(tag, from, 0.21f, 1.05f);
            float travel = healing ? 0.24f : 0.12f;
            _shots.Play("Glow", from, 0.14f, 0.55f, 0.16f, Vector2.zero, tint);
            _shots.Play(healing ? "PJ_Heal" : "PJ_SwordWave", from, travel,
                healing ? 0.6f : 0.95f, healing ? 0.75f : 1.55f,
                (to - from) / travel, tint, healing ? 0f : angle - 90f);
            _shots.Play(healing ? "SelectRing" : "PJ_SwordWaveSkill", to, healing ? 0.45f : 0.2f,
                0.4f, healing ? 1.7f : 1.35f, Vector2.zero, tint, delay: travel);
            return true;
        }

        /// <summary>a → b 를 잇는 얇은 빛줄기 (월드 단위 폭) — 누가 누구를 쳤는지 잇는 선.</summary>
        void SpawnLine(Vector2 a, Vector2 b, Color c, float dur, float width)
        {
            _shots.Beam(a, b, c, dur, width);
        }

        Vector2 SkillCaptionPosition(Vector2 target)
        {
            var boss = W?.Boss;
            if (boss != null && !boss.Dead && _enemies.TryGetValue(boss.Id, out var visual))
            {
                var bounds = visual.Body.bounds;
                if (Mathf.Abs(target.x - bounds.center.x) <= bounds.extents.x + 0.45f &&
                    target.y >= bounds.min.y - 0.5f && target.y <= bounds.max.y)
                    return new Vector2(target.x, Mathf.Max(bounds.max.y + 0.35f, boss.Pos.y + 4.35f));
            }
            return target + Vector2.up * 1.95f;
        }

        /// <summary>선택한 기술의 대상 위에 이름을 띄우고 첫 발동에는 주인을 고리로 표시한다.</summary>
        void ShowSkillProc(BattleEvent ev)
        {
            if (string.IsNullOrEmpty(ev.Key) || !DB.Skills.TryGetValue(ev.Key, out var skill)) return;
            if (skill.OwnerType == "Equip")
            {
                if (_innateShown.Add(ev.Key))
                    FloatText?.Invoke(SkillCaptionPosition(ev.Pos), DB.Text(skill.NameKey), new Color(1f, 0.88f, 0.44f), 13f);
                return;
            }
            if (!S.RunSkills.Contains(ev.Key)) { ShowInnateProc(ev, skill); return; }
            bool first = _firstSkills.Remove(ev.Key);
            if (!first && _procShown.TryGetValue(ev.Key, out var last) && _viewTime - last < 2.5f) return;
            _procShown[ev.Key] = _viewTime;
            string name = DB.Text(skill.NameKey, ev.Key);
            int slot = ev.SourceSlot;
            bool minion = slot >= 0 && slot < _slots.Length && S.Board.Slots[slot] != null;
            var color = minion ? RoleColor(S.Board.Slots[slot].Type.SkillTag) : new Color(1f, 0.88f, 0.44f);
            var at = minion ? _slots[slot].Pos + Vector2.up * 0.7f : ev.SrcPos;
            FloatText?.Invoke(SkillCaptionPosition(ev.Pos), first ? name + "!" : name, first ? new Color(1f, 0.88f, 0.44f) : color, first ? 15f : 12.5f);
            if (first)
            {
                _shots.Play("SelectRing", at - Vector2.up * 0.5f, 0.4f, 0.6f, 1.6f, Vector2.zero, new Color(1f, 0.88f, 0.44f));
                Sound.Play("Spotlight", 0.6f, 0.15f);
            }
            Trace?.Invoke($"기술 발동 {name}{(first ? " (첫 발동)" : "")}");
        }

        readonly HashSet<string> _innateShown = new HashSet<string>();
        float _innateLabelAt = -99f;

        /// <summary>
        /// 유닛 고유 기술이 발동하면 대상 위에 역할 색으로 이름을 띄운다.
        /// 웨이브마다 칸 · 기술별 첫 발동은 조금 크게 + 작은 고리, 그 뒤로는 같은 기술 3초에 한 번 · 화면 전체 0.35초에 한 번까지 (여러 마리가 겹쳐도 읽히게).
        /// </summary>
        void ShowInnateProc(BattleEvent ev, PassiveSkillRow skill)
        {
            int slot = ev.SourceSlot;
            var unit = slot >= 0 && slot < _slots.Length ? S.Board.Slots[slot] : null;
            if (unit == null || System.Array.IndexOf(unit.Def.PassiveSkillList, ev.Key) < 0) return;
            bool first = _innateShown.Add(slot + "|" + ev.Key);
            bool recent = _procShown.TryGetValue(ev.Key, out var last);
            // 같은 기술을 같은 종류 양 여러 마리가 거의 동시에 쓰면 이름은 한 번만 (첫 발동이어도 0.6초 안이면 고리만)
            if (first && recent && _viewTime - last < 0.6f)
            {
                _shots.Play("SelectRing", _slots[slot].Pos + Vector2.up * 0.2f, 0.32f, 0.5f, 1.3f, Vector2.zero, RoleColor(unit.Type.SkillTag));
                return;
            }
            if (!first && ((recent && _viewTime - last < 3f) || _viewTime - _innateLabelAt < 0.35f)) return;
            _procShown[ev.Key] = _viewTime;
            _innateLabelAt = _viewTime;
            var color = RoleColor(unit.Type.SkillTag);
            var at = _slots[slot].Pos + Vector2.up * 0.7f;
            string name = DB.Text(skill.NameKey, ev.Key);
            FloatText?.Invoke(SkillCaptionPosition(ev.Pos), first ? name + "!" : name, color, first ? 13.5f : 12f);
            if (first) _shots.Play("SelectRing", at - Vector2.up * 0.5f, 0.32f, 0.5f, 1.3f, Vector2.zero, color);
            Trace?.Invoke($"고유 기술 발동 {unit.Name} · {name}{(first ? " (웨이브 첫 발동)" : "")}");
        }

        /// <summary>한 번의 광역 · 관통이 여러 마리를 맞힘 — 실제로 맞은 수만 띄운다. 고르지 않은 기본 광역은 3마리부터, 같은 주인은 0.8초에 한 번.</summary>
        void ShowMultiHit(BattleEvent ev)
        {
            int n = Mathf.RoundToInt(ev.Value);
            bool chosen = !string.IsNullOrEmpty(ev.Key) && S.RunSkills.Contains(ev.Key);
            bool pierce = ev.Radius <= 0f;
            if (!chosen && !pierce && n < 3) return;
            if (_multiShown.TryGetValue(ev.Source, out var last) && _viewTime - last < 0.8f && n < 4) return;
            _multiShown[ev.Source] = _viewTime;
            var color = n >= 3 ? new Color(1f, 0.85f, 0.3f) : new Color(0.85f, 0.95f, 1f);
            FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.3f), pierce ? $"관통 {n}마리!" : $"{n}마리 적중!", color, 13.5f + Mathf.Min(n, 6) * 0.6f);
            if (!pierce && n >= 3)
                _shots.Play("PJ_Shockwave", ev.Pos + new Vector2(0f, 0.3f), 0.35f, 0.4f, Mathf.Max(1.6f, ev.Radius * 2f + 0.4f), Vector2.zero, new Color(color.r, color.g, color.b, 0.6f));
            Trace?.Invoke($"다중 적중 {n} ({(pierce ? "관통" : "광역")}{(chosen ? " · 고른 기술" : "")})");
        }

        /// <summary>웨이브를 끝낸 마지막 처치 — 일반 처치와 다른 금빛 고리 · 별 · 문구 · 효과음. 다음 입력은 늦추지 않는다 (종료 대기 0.9초 안에서 끝남).</summary>
        void ShowFinalKill(BattleEvent ev)
        {
            bool boss = W?.Boss != null && ev.EntityId == W.Boss.Id;
            var p = ev.Pos + new Vector2(0f, 0.45f);
            _shots.Play("PJ_Shockwave", p, 0.5f, 0.6f, 4.4f, Vector2.zero, new Color(1f, 0.88f, 0.4f, 0.85f));
            Spawn("Glow", p, 0.45f, 0.9f, 3.2f, Vector2.zero, new Color(1f, 1f, 0.9f, 0.9f));
            for (int k = 0; k < 8; k++)
            {
                float a = k / 8f * Mathf.PI * 2f;
                SpawnSprite(SpriteLib.FieldIcon("Star"), p, 0.55f, 0.32f, 0.12f, new Vector2(Mathf.Cos(a), Mathf.Sin(a) * 0.8f + 0.6f) * 3.2f, new Color(1f, 0.9f, 0.4f), true);
            }
            string finisher = SourceName(ev.Source);
            string label = boss ? "보스 처치!" : "마지막 늑대!";
            if (boss && !string.IsNullOrEmpty(finisher)) label = $"{finisher} · 보스 처치!";
            FloatText?.Invoke(p + new Vector2(0f, 1.3f), label, new Color(1f, 0.88f, 0.4f), 16f);
            Sound.Play("FinalKill", 0.9f, 0.3f);
            Haptics.Medium();
            Trace?.Invoke("마지막 처치");
            FinalKill?.Invoke(ev.Pos, boss);
        }

        /// <summary>
        /// 울타리 위기 · 회복 — 33% 아래로 처음 들어가면 한 번 휘청하며 기울고 삐걱, 수리로 42% 이상이 되면 반대로 살짝 넘어갔다 다시 서며 맞물림.
        /// 두 경계를 나눠 두어 체력이 경계를 오가도 반복되지 않는다 (진입은 1.5초에 한 번까지).
        /// </summary>
        void UpdateCrisis(BarV bv, Vector2 pos, float r, bool alive, float dt)
        {
            if (!bv.Init)
            {
                bv.Init = true;
                bv.Crisis = alive && r < CrisisIn;
                bv.Tilt = bv.Crisis ? CrisisTilt : 0f;
            }
            else if (!bv.Crisis && alive && r < CrisisIn && _viewTime - bv.CrisisAt > 1.5f)
            {
                bv.Crisis = true;
                bv.CrisisAt = _viewTime;
                bv.TiltVel += 160f;
                _forge.Cue("chipwood",pos,.87f,"wall.crisis");
                _forge.Cue("warning",pos,.78f,"wall.crisis");
                Sound.Play("Creak", 0.85f, 0.4f);
                Haptics.Light();
                FloatText?.Invoke(pos + new Vector2(0f, 2.74f), "울타리가 기울었다!", new Color(1f, 0.62f, 0.3f), 13f);
                Trace?.Invoke($"울타리 위기 진입 {r * 100f:0}%");
            }
            else if (bv.Crisis && (!alive || r >= CrisisOut))
            {
                bv.Crisis = false;
                if (alive)
                {
                    bv.TiltVel -= 220f;
                    _forge.Cue("fort",pos,.91f,"wall.lock",.12f);
                    bv.Shake = Mathf.Max(bv.Shake, 0.22f);
                    Sound.Play("WoodLock", 0.9f, 0.3f);
                    string who = _viewTime - _lastRepairAt < 1.2f ? SourceName(_lastRepairSrc) : null;
                    FloatText?.Invoke(pos + new Vector2(0f, 1.6f), who != null ? $"{Josa.IGa(who)} 울타리를 살렸다!" : "울타리 복구!", new Color(0.55f, 1f, 0.6f), 13f);
                    Spawn("Glow", pos + new Vector2(0f, 0.5f), 0.45f, 0.8f, 2.4f, Vector2.zero, new Color(0.6f, 1f, 0.6f, 0.8f));
                    Trace?.Invoke($"울타리 회복 {r * 100f:0}% ({who ?? "이벤트 · 수리"})");
                }
                else { bv.Tilt = 0f; bv.TiltVel = 0f; }   // 무너짐은 기존 파괴 연출(파편 · 효과음 · 진동)이 맡는다
            }
            // 기울기 스프링 (뷰 시간 — 배속 · 일시 정지를 따른다)
            float target = bv.Crisis ? CrisisTilt : 0f;
            bv.TiltVel += (target - bv.Tilt) * 120f * dt;
            bv.TiltVel *= Mathf.Exp(-9f * dt);
            bv.Tilt += bv.TiltVel * dt;
        }

        string SourceName(int source)
        {
            if (source == 1) return DB.UnitName(S.HeroDef.Key);
            int slot = source - 2;
            if (source >= 2 && slot < _slots.Length && S.Board.Slots[slot] != null) return S.Board.Slots[slot].Name;
            return null;
        }

        readonly HashSet<string> _skillsSeen = new HashSet<string>();
        bool _skillsInit;

        /// <summary>새 웨이브 — 선제 타격 · 발동 표시 간격을 다시 세고, 지난 웨이브 뒤에 고른 기술은 첫 발동을 크게 보여 줄 목록에 넣는다.</summary>
        void BeginWaveIfNew()
        {
            if (W == null || W == _lastWorld) return;
            _lastWorld = W;
            _nextBite=0f;
            _previousShots.Clear();
            _firstHitShown = false;
            _eliteAnnounced = false;
            _procShown.Clear();
            _multiShown.Clear();
            _innateShown.Clear();
            foreach (var k in S.RunSkills) if (_skillsSeen.Add(k) && _skillsInit) _firstSkills.Add(k);
            _skillsInit = true;
            Trace?.Invoke($"웨이브 시작 (늑대 {W.TotalEnemies}마리)");
        }

        public void ChoiceApplied(ChoiceRow card, Sprite icon, Vector2 origin)
        {
            if (!string.IsNullOrEmpty(card.SkillKey)) _firstSkills.Add(card.SkillKey);
            if (Meta.Outgame.P?.ReduceBattleEffects!=true)
            {
                ForgeChoice(card,icon,origin);
                return;
            }
            if (card.TagTarget == "Hero")
            {
                var destination = S.Map.Hero + Vector2.up;
                SpawnSprite(icon, origin, 0.28f, 0.8f, 0.45f, (destination - origin) / 0.28f, null, false);
            }
            foreach (int slot in S.Board.Order)
            {
                var unit = S.Board.Slots[slot];
                if (unit == null || (unit.Type.SkillTag != card.TagTarget && card.TagTarget != "Minion")) continue;
                var sv = _slots[slot];
                var target = sv.Pos + Vector2.up * 0.7f;
                const float travel = 0.28f;
                SpawnSprite(icon, origin, travel, 0.8f, 0.45f, (target - origin) / travel, null, false);
                sv.MergeFlash = 0.55f;
            }
        }

        public bool MergeArriving(int slot)
        {
            foreach (var merge in _merges)
                if (merge.ResultSlot == slot) return true;
            return false;
        }

        public Vector2 SlotWorld(int slot) => _slots[slot].Pos;

        public bool SlotUsable(int slot) => slot >= 0 && slot < _slots.Length && S.Board.IsUsable(slot);

        // ------------------------------------------------------------------ input

        public void SlotDown(int slot)
        {
            if (ReplaceMode || _dragSource >= 0) return;
            if (S.Board.Slots[slot] == null) return;
            PressedSlot = slot;
            _pressTime = Time.unscaledTime;
            _infoShown = false;
        }

        public void SlotEnter(int slot)
        {
            if (PressedSlot < 0 || slot == PressedSlot || S.Board.Slots[slot] == null) return;
            PressedSlot = slot;
            if (_infoShown) LongPress?.Invoke(slot);
        }

        public void SlotUp(int slot)
        {
            if (PressedSlot < 0) return;
            PressedSlot = -1;
            if (_infoShown) ReleasePress?.Invoke();
            _infoShown = false;
        }

        public void SlotClick(int slot)
        {
            if (ReplaceMode && S.Board.Slots[slot] != null) SlotTapped?.Invoke(slot);
        }

        bool CanDragSlot(int slot) => SlotUsable(slot) && !MergeArriving(slot) && _slots[slot].HoldStar == 0;

        internal void BeginSlotDrag(int slot, PointerEventData e)
        {
            if (_dragSource >= 0 || e.button != PointerEventData.InputButton.Left || ReplaceMode ||
                !_rc.CanReposition || !CanDragSlot(slot) || S.Board.Slots[slot] == null ||
                e.pressEventCamera == null) return;

            ForceRelease();
            _dragSource = slot;
            _dragPointer = e.pointerId;
            _dragMinion = S.Board.Slots[slot];
            var body = _slots[slot].Minion;
            if (_dragPreview == null) _dragPreview = MakeSr("DragPreview", null, SortFx + 10);
            _dragPreview.sprite = body.sprite;
            _dragPreview.flipX = body.flipX;
            _dragPreview.transform.localScale = body.transform.localScale;
            _dragPreview.color = new Color(1f, 1f, 1f, 0.9f);
            _dragPreview.enabled = true;
            UpdateSlotDrag(e);
        }

        internal void UpdateSlotDrag(PointerEventData e)
        {
            if (_dragSource < 0 || e.pointerId != _dragPointer) return;
            var camera = e.pressEventCamera;
            if (camera == null || !_rc.CanReposition || ReplaceMode || S.Board.Slots[_dragSource] != _dragMinion)
            {
                ClearSlotDrag();
                return;
            }

            var screenPoint = new Vector3(e.position.x, e.position.y, camera.WorldToScreenPoint(_slots[_dragSource].Pos).z);
            var worldPoint = camera.ScreenToWorldPoint(screenPoint);
            var source = _slots[_dragSource];
            var scale = _dragPreview.transform.localScale;
            var offset = ScaledOffset(source.PivotOffset, _dragPreview.flipX, scale);
            _dragPreview.transform.position = worldPoint + Vector3.up * 0.22f + (Vector3)offset;
            var hit = e.pointerCurrentRaycast.gameObject;
            var target = hit != null ? hit.GetComponent<SlotTouch>() : null;
            int slot = target != null && target.View == this ? target.Slot : -1;
            if (slot >= 0 && TileMap)
            {
                // 몸통 터치 영역이 옆 칸을 덮으면 손가락 아래의 타일을 우선한다.
                var cell = _mapGo.GetComponent<Grid>().WorldToCell(worldPoint);
                int tileSlot = System.Array.IndexOf(S.Map.SlotCells, cell);
                if (tileSlot >= 0) slot = tileSlot;
            }
            _dragTarget = slot != _dragSource && CanDragSlot(slot) ? slot : -1;
        }

        internal void EndSlotDrag(PointerEventData e)
        {
            if (_dragSource < 0 || e.pointerId != _dragPointer) return;
            UpdateSlotDrag(e);
            if (_dragTarget >= 0 && !TouchCanceled(e) && CanDragSlot(_dragSource) && _rc.TryReposition(_dragSource, _dragTarget, _dragMinion))
            {
                var source = _slots[_dragSource];
                var target = _slots[_dragTarget];
                (source.FirstAction, target.FirstAction) = (target.FirstAction, source.FirstAction);
            }
            ClearSlotDrag();
        }

        /// <summary>전화 · 알림창 때문에 시스템이 터치를 취소했는지 — 손을 뗀 것이 아니므로 옮기지 않는다.</summary>
        static bool TouchCanceled(PointerEventData e)
        {
            var screen = UnityEngine.InputSystem.Touchscreen.current;
            if (screen == null || !(e is UnityEngine.InputSystem.UI.ExtendedPointerEventData touch) || touch.touchId == 0) return false;
            foreach (var t in screen.touches)
                if (t.touchId.ReadValue() == touch.touchId) return t.phase.ReadValue() == UnityEngine.InputSystem.TouchPhase.Canceled;
            return false;
        }

        int _dragLost;

        /// <summary>
        /// 손 떼기 신호가 끝내 오지 않은 끌기 정리 (펜 · 마우스가 끼어들어 터치가 끊긴 경우 등) — 그대로 두면 잔상이 남고
        /// 다시 옮기거나 길게 눌러 볼 수 없다. 정상적으로 뗀 프레임의 EndDrag 가 먼저 처리되도록 몇 프레임 기다린다.
        /// </summary>
        public void WatchDrag(bool pressed)
        {
            _dragLost = _dragSource < 0 || pressed ? 0 : _dragLost + 1;
            if (_dragLost >= 4) ClearSlotDrag();
        }

        internal void CancelInput()
        {
            ForceRelease();
            ClearSlotDrag();
        }

        void ClearSlotDrag()
        {
            _dragSource = _dragTarget = -1;
            _dragLost = 0;
            _dragMinion = null;
            if (_dragPreview != null) _dragPreview.enabled = false;
        }

        /// <summary>EventSystem 이 놓친 손 떼기 보정.</summary>
        public void ForceRelease()
        {
            if (PressedSlot < 0) return;
            PressedSlot = -1;
            if (_infoShown) ReleasePress?.Invoke();
            _infoShown = false;
        }

        public bool IsPressing => PressedSlot >= 0;
    }
}
