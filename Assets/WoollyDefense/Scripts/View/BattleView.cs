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
    public class SlotTouch : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerClickHandler
    {
        public int Slot;
        public BattleView View;
        public void OnPointerDown(PointerEventData e) => View.SlotDown(Slot);
        public void OnPointerUp(PointerEventData e) => View.SlotUp(Slot);
        public void OnPointerEnter(PointerEventData e) => View.SlotEnter(Slot);
        public void OnPointerClick(PointerEventData e) => View.SlotClick(Slot);
    }

    /// <summary>
    /// 전투 장면 렌더링 (월드 스프라이트). 런 상태(RunState)와 진행 중인 전투(BattleWorld)를 읽어 매 프레임 동기화하고,
    /// 시뮬레이션 이벤트를 숫자 · 이펙트로 바꾼다. 화면 위 UI 오버레이(숫자 · 성급 뱃지)는 InGameScreen 이 그린다.
    /// </summary>
    public class BattleView
    {
        public readonly GameObject Root;
        readonly RunController _rc;
        RunState S => _rc.S;
        BattleWorld W => _rc.Battle;

        // 콜백 (InGameScreen 이 UI 로 그림)
        public Action<Vector2, string, Color, float> FloatText;      // 월드 위치, 문구, 색, 크기
        public Action<int, Vector2, int> NormalDamage;
        public Action WallBroken;
        public Action<int> LongPress;                                // 칸 → 미니언 정보
        public Action ReleasePress;
        public Action<int> SlotTapped;
        public Action<string, string> BossAppear;                    // unitKey, 이름

        /// <summary>QA 봇이 길게 누르기를 흉내 낼 때 (실제 포인터가 눌려 있지 않아도 놓지 않음).</summary>
        public static bool SimulatedHold;
        public int PressedSlot = -1;
        float _pressTime;
        bool _infoShown;

        const int SortBg = -30000, SortPlate = -20000, SortFx = 20000;
        const float PlateScale = 0.95f, MinionVisual = 1.2f, HeroVisual = 1.12f;

        class SlotV
        {
            public SpriteRenderer Plate, Minion, Shadow, Block, Ring, Glow, Plus;
            public RunMinion Shown;
            public float Pop, MergeFlash;
            public Vector2 Pos;
        }

        class UnitV
        {
            public GameObject Go;
            public SpriteRenderer Body, Shadow, HpBg, HpFill, EliteMark, ControlMark;
            public float Dying = -1f;
            public Enemy E;
            public float Bob;
        }

        class BarV
        {
            public GameObject Go;
            public SpriteRenderer Body, HpBg, HpFill, Crack;
            public float Shake;
        }

        class FxV
        {
            public SpriteRenderer Sr;
            public float Life, Dur;
            public Sprite[] Frames;
            public Vector3 Scale0, Scale1;
            public Color C0;
            public Vector2 Vel;
            public bool Gravity = true;
        }

        readonly SlotV[] _slots;
        readonly Dictionary<int, UnitV> _enemies = new Dictionary<int, UnitV>();
        readonly List<UnitV> _dying = new List<UnitV>();
        readonly List<BarV> _bars = new List<BarV>();
        readonly Dictionary<int, SpriteRenderer> _proj = new Dictionary<int, SpriteRenderer>();
        readonly List<FxV> _fx = new List<FxV>();
        readonly Stack<SpriteRenderer> _pool = new Stack<SpriteRenderer>();
        SpriteRenderer _backdrop, _hero, _heroShadow, _heroHpBg, _heroHpFill;
        /// <summary>전투 맵 타일맵 (Resources/Map/&lt;Key&gt;.prefab). 없으면 예전 한 장짜리 배경을 쓴다.</summary>
        GameObject _mapGo;
        bool TileMap => _mapGo != null;
        readonly HashSet<int> _seenProj = new HashSet<int>();
        float _spawnWarn;
        public bool ReplaceMode;

        public BattleView(RunController rc)
        {
            _rc = rc;
            Root = new GameObject("BattleView");
            var map = S.Map;

            BuildMap(map);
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
                sv.Glow.transform.position = sv.Pos + new Vector2(0f, 0.4f);
                sv.Glow.transform.localScale = Vector3.one * 2.2f;
                sv.Glow.color = new Color(1f, 1f, 0.6f, 0f);
                sv.Shadow = MakeSr("Shadow", SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), SortPlate + 2);
                sv.Shadow.transform.position = sv.Pos + new Vector2(0f, 0.05f);
                sv.Shadow.transform.localScale = new Vector3(0.75f, 0.75f, 1f);
                sv.Shadow.enabled = false;
                sv.Minion = MakeSr("Minion", null, 0);
                sv.Minion.transform.position = sv.Pos;
                sv.Ring = MakeSr("Ring", SpriteLib.Fx("SelectRing"), SortPlate + 3);
                sv.Ring.transform.position = sv.Pos + new Vector2(0f, 0.08f);
                sv.Ring.transform.localScale = new Vector3(1.15f, 1.15f, 1f);
                sv.Ring.enabled = false;
                if (TileMap && usable)
                {
                    // 빈 칸 표시 '+' (전투 기획서 p.04) — 칸 타일 가운데
                    sv.Plus = MakeSr("Plus", SpriteLib.Icon("Plus"), SortPlate + 1);
                    sv.Plus.transform.position = sv.Pos + new Vector2(0f, -MapBaker.FootOffset);
                    sv.Plus.transform.localScale = Vector3.one * 0.3f;
                    sv.Plus.color = new Color(0.45f, 0.38f, 0.3f, 0.45f);
                }
                sv.Block = MakeSr("Block", SpriteLib.Fx("SlotBlock"), SortFx - 10);
                sv.Block.transform.position = sv.Pos + new Vector2(0f, 0.55f);
                sv.Block.transform.localScale = Vector3.one * 1.2f;
                sv.Block.enabled = false;
                if (usable)
                {
                    var col = sv.Plate.gameObject.AddComponent<BoxCollider2D>();
                    if (TileMap)
                    {
                        // 칸 한 장 + 위로 솟은 미니언 몸통
                        col.size = new Vector2(map.CellSize * 0.96f, map.CellSize * 1.3f);
                        col.offset = new Vector2(0f, map.CellSize * 0.42f);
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
            _hero = MakeSr("Hero", SpriteLib.Unit(S.HeroDef.Key), 0);
            _hero.transform.position = map.Hero;
            _heroHpBg = MakeSr("HeroHpBg", SpriteLib.White, SortFx - 20);
            _heroHpFill = MakeSr("HeroHpFill", SpriteLib.White, SortFx - 19);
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
            var marks = MapBaker.Layer(_mapGo, MapBaker.Markers);
            if (marks != null)
            {
                var r = marks.GetComponent<TilemapRenderer>();
                if (r != null) r.enabled = false;
            }
            var slots = MapBaker.Layer(_mapGo, MapBaker.SlotsLayer);
            if (slots != null && map.SlotCells != null)
                for (int i = 0; i < map.SlotCells.Length; i++)
                    if (!S.Board.IsUsable(i)) slots.SetTile(map.SlotCells[i], null);
        }

        public void FitBackdrop(float bottom, float top)
        {
            if (_backdrop == null || _backdrop.sprite == null) return;
            var size = _backdrop.sprite.bounds.size;
            _backdrop.transform.position = new Vector3(-size.x * 0.5f, bottom, 0f);
            _backdrop.transform.localScale = new Vector3(1f, (top - bottom) / size.y, 1f);
        }

        public void Dispose() => UnityEngine.Object.Destroy(Root);

        // ------------------------------------------------------------------ frame

        public void Update(float dt)
        {
            HandleEvents();
            // 늑대가 나오기 1초 전부터 길 입구에 빨간 화살표
            if (W != null && !W.IsBossWave && !W.Ended && W.NextSpawnIn <= 1f && Time.unscaledTime - _spawnWarn > 1.6f)
            {
                _spawnWarn = Time.unscaledTime;
                WarnSpawn();
            }
            _motionTime += dt;
            var outcome = W?.Outcome ?? BattleOutcome.None;
            if (_rc.Result != null) outcome = _rc.Result.Victory ? BattleOutcome.Cleared : BattleOutcome.HeroDead;
            _outcomeTime = outcome == _visibleOutcome ? _outcomeTime + dt : 0f;
            _visibleOutcome = outcome;
            SyncHero(dt);
            SyncSlots(dt);
            SyncBarricades(dt);
            SyncEnemies(dt);
            SyncProjectiles();
            UpdateFx(dt);
            if (PressedSlot >= 0 && !_infoShown && Time.unscaledTime - _pressTime >= DB.RuleFloat("MinionInfoInput", 0.4f))
            {
                _infoShown = true;
                LongPress?.Invoke(PressedSlot);
            }
        }

        float _motionTime, _outcomeTime;
        BattleOutcome _visibleOutcome;

        Sprite CurrentPose(string key, float attack, float skill, float summon, float idleOffset)
        {
            if (_visibleOutcome != BattleOutcome.None)
            {
                var pose = _visibleOutcome == BattleOutcome.Cleared ? SpriteLib.Pose.Victory : SpriteLib.Pose.Defeat;
                return SpriteLib.UnitPose(key, pose, (int)(_outcomeTime / 0.14f));
            }
            if (summon > 0f) return SpriteLib.UnitPose(key, SpriteLib.Pose.Summon, (int)((1f - summon / 0.35f) * 4));
            if (skill > 0f) return SpriteLib.UnitPose(key, SpriteLib.Pose.Skill, (int)((1f - skill / 0.45f) * 4));
            if (attack > 0f) return SpriteLib.UnitPose(key, SpriteLib.Pose.Attack, (int)((1f - attack / 0.2f) * 4));
            return SpriteLib.UnitPose(key, SpriteLib.Pose.Idle, (int)((_motionTime + idleOffset) * 5f) % 4);
        }

        void SyncHero(float dt)
        {
            float atk = W?.Hero.AttackAnim ?? 0f;
            float ab = W?.Hero.AbilityAnim ?? 0f;
            float s = S.HeroDef.Scale * HeroVisual;
            _hero.sprite = CurrentPose(S.HeroDef.Key, atk, ab, Mathf.Max(0f, 0.35f - _motionTime), 0f);
            _hero.transform.localScale = Vector3.one * s;
            _hero.sortingOrder = Order(S.Map.Hero.y);
            float hurt = W?.Hero.HurtFlash ?? 0f;
            _hero.color = hurt > 0f ? new Color(1f, 0.55f, 0.55f) : Color.white;
            float ratio = Mathf.Clamp01(S.HeroHp / Mathf.Max(1f, S.HeroMaxHp));
            SetBar(_heroHpBg, _heroHpFill, S.Map.Hero + new Vector2(0f, -0.2f), 1.3f, 0.12f, ratio, WoollyDefense.UI.Pal.HeroHealth(ratio));
        }

        void SetBar(SpriteRenderer bg, SpriteRenderer fill, Vector2 center, float w, float h, float ratio, Color c)
        {
            // SpriteLib.White = 1 월드 단위 정사각형 → 스케일이 곧 크기
            bg.transform.position = center;
            bg.transform.localScale = new Vector3(w + 0.08f, h + 0.08f, 1f);
            bg.color = new Color(0.17f, 0.15f, 0.2f, 0.95f);
            fill.transform.position = center + new Vector2(-w * (1f - ratio) / 2f, 0f);
            fill.transform.localScale = new Vector3(Mathf.Max(0.0001f, w * ratio), h, 1f);
            fill.color = c;
        }

        void SyncSlots(float dt)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                var sv = _slots[i];
                var m = S.Board.Slots[i];
                if (m != sv.Shown)
                {
                    sv.Shown = m;
                    if (m != null) sv.Pop = 0.35f;
                }
                sv.Pop = Mathf.Max(0f, sv.Pop - dt);
                sv.MergeFlash = Mathf.Max(0f, sv.MergeFlash - dt);
                bool has = m != null;
                if (sv.Plus != null) sv.Plus.enabled = !has;
                if (!TileMap) sv.Plate.sprite = SpriteLib.Battle(has ? "SlotPlate" : "SlotEmpty", new Vector2(0.5f, 0.45f), 100f);
                sv.Minion.enabled = has;
                sv.Shadow.enabled = has;
                if (has)
                {
                    float sc = RunState.StarScale(m.Star) * m.Def.Scale * MinionVisual;
                    float attack = 0f, skill = 0f;
                    if (W != null)
                        foreach (var mu in W.Minions)
                            if (mu.Slot == i) { attack = mu.AttackAnim; skill = mu.SkillAnim; break; }
                    sv.Minion.sprite = CurrentPose(m.UnitKey, attack, skill, sv.Pop, i * 0.13f);
                    sv.Minion.transform.localScale = Vector3.one * sc;
                    sv.Minion.flipX = sv.Pos.x < 0f;
                    sv.Minion.sortingOrder = Order(sv.Pos.y);
                }
                bool blocked = W != null && W.IsSlotBlocked(i) && has;
                sv.Block.enabled = blocked;
                if (blocked) sv.Block.transform.localScale = Vector3.one * (1.15f + Mathf.Sin(Time.time * 8f) * 0.05f);
                sv.Minion.color = blocked ? new Color(0.65f, 0.55f, 0.8f) : Color.white;
                bool ring = PressedSlot == i && has;
                bool replace = ReplaceMode && has;
                sv.Ring.enabled = ring || replace;
                float held = ring ? Mathf.Clamp01((Time.unscaledTime - _pressTime) / Mathf.Max(0.01f, DB.RuleFloat("MinionInfoInput", 0.4f))) : 1f;
                sv.Ring.transform.localScale = Vector3.one * Mathf.Lerp(0.72f, 1.15f, held);
                if (replace) sv.Ring.color = new Color(1f, 1f, 1f, 0.5f + 0.5f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f)));
                else sv.Ring.color = new Color(1f, 0.9f, 0.3f);
                var gc = sv.Glow.color;
                gc.a = Mathf.Max(sv.MergeFlash / 0.6f, 0f) * 0.9f;
                sv.Glow.color = gc;
            }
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
                bv.HpBg = MakeSr("BarHpBg", SpriteLib.White, SortFx - 30);
                bv.HpFill = MakeSr("BarHpFill", SpriteLib.White, SortFx - 29);
                bv.HpBg.transform.SetParent(bv.Go.transform, true);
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
                float shake = 0f;
                if (W != null && i < W.Barricades.Count && W.Barricades[i].HitFlash > 0f) shake = 0.04f;
                bv.Shake = Mathf.Max(0f, bv.Shake - dt);
                float pop = bv.Shake > 0f ? 1f + bv.Shake : 1f;
                bv.Go.transform.position = new Vector3(pos.x + Mathf.Sin(Time.time * 60f) * shake, y, 0f);
                bv.Body.transform.localRotation = Quaternion.Euler(0f, 0f, across ? 90f : 0f);
                // 타일 한 칸 폭에 맞춘다 (원본 울타리 시안 2.7m)
                float wScale = TileMap ? S.Map.CellSize * 1.12f / 2.7f : 1f;
                bv.Body.transform.localScale = new Vector3((i == 0 ? 1f : 0.85f) * wScale, TileMap ? 0.75f : 1f, 1f) * pop;
                bv.Body.sortingOrder = Order(y) - 5;
                // 파손 3단계 (100~67 온전 · 66~34 금 · 33~1 파손 · 0 무너짐)
                bv.Body.color = !alive ? new Color(0.45f, 0.35f, 0.3f, 0.45f) : r > 0.66f ? Color.white : r > 0.33f ? new Color(0.95f, 0.88f, 0.8f) : new Color(0.9f, 0.72f, 0.65f);
                // 파손 단계 겹침 그림 — 금 1개 / 금 3개 (무너지면 반투명만)
                bv.Crack.sprite = !alive || r > 0.66f ? null : SpriteLib.Unit(r > 0.33f ? "90001_Barricade_Crack1" : "90001_Barricade_Crack3");
                bv.Crack.sortingOrder = bv.Body.sortingOrder + 1;
                var c = r > 0.66f ? new Color(0.36f, 0.78f, 0.35f) : r > 0.33f ? new Color(0.98f, 0.8f, 0.25f) : new Color(0.9f, 0.3f, 0.28f);
                SetBar(bv.HpBg, bv.HpFill, pos + new Vector2(0f, across ? 1.05f : 0.75f), TileMap ? 1.2f : 1.6f, 0.16f, r, c);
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
                        uv.Go.transform.SetParent(Root.transform, false);
                        uv.Shadow = MakeSr("Shadow", SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), SortPlate + 4);
                        uv.Shadow.transform.SetParent(uv.Go.transform, false);
                        uv.Shadow.transform.localScale = new Vector3(0.7f, 0.7f, 1f) * (e.IsBoss ? 1.8f : 1f);
                        var body = new GameObject("Body");
                        body.transform.SetParent(uv.Go.transform, false);
                        uv.Body = body.AddComponent<SpriteRenderer>();
                        uv.Body.sprite = SpriteLib.Unit(e.Def.Key);
                        uv.HpBg = MakeSr("HpBg", SpriteLib.White, SortFx - 40);
                        uv.HpFill = MakeSr("HpFill", SpriteLib.White, SortFx - 39);
                        uv.HpBg.transform.SetParent(uv.Go.transform, true);
                        uv.HpFill.transform.SetParent(uv.Go.transform, true);
                        if (e.IsElite && !e.IsBoss)
                        {
                            uv.EliteMark = MakeSr("EliteMark", SpriteLib.Icon("Star"), SortFx - 38);
                            uv.EliteMark.transform.SetParent(uv.Go.transform, false);
                            uv.EliteMark.transform.localScale = Vector3.one * 0.32f;
                        }
                        _enemies[e.Id] = uv;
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
                    if (uv.Dying < 0f) { uv.Dying = 0.35f; _dying.Add(uv); }
                    gone.Add(kv.Key);
                    continue;
                }
                bool walking = !e.InQueue && !e.Stopped && e.KnockDur <= 0f;
                uv.Bob += dt * (walking ? 12f : 3f);
                float baseScale = e.Def.Scale * (e.IsBoss ? 1.6f : 1f);
                float atk = e.AttackAnim > 0f ? Mathf.Sin(e.AttackAnim / 0.25f * Mathf.PI) : 0f;
                float hop = walking ? Mathf.Abs(Mathf.Sin(uv.Bob)) * 0.08f : 0f;
                uv.Go.transform.position = new Vector3(e.Pos.x, e.Pos.y - atk * 0.12f, 0f);
                uv.Body.transform.localPosition = new Vector3(0f, hop, 0f);
                float lean = walking ? Mathf.Sin(uv.Bob) * (e.IsBoss ? 2f : 4f) : 0f;
                uv.Body.transform.localRotation = Quaternion.Euler(0f, 0f, lean);
                uv.Body.transform.localScale = new Vector3(baseScale * (1f + atk * 0.08f), baseScale * (1f - atk * 0.05f), 1f);
                // 가로로 걷는 구간에서는 걷는 쪽을 보게 뒤집는다 (후퇴 중엔 반대)
                var heading = W.Map.Tangent(e.Dist) * (e.Retreating ? -1f : 1f);
                if (Mathf.Abs(heading.x) > 0.5f) uv.Body.flipX = heading.x > 0f;
                uv.Body.sortingOrder = Order(e.Pos.y);
                Color tint = Color.white;
                bool controlled = false;
                foreach (var b in e.Buffs)
                {
                    controlled |= b.Kind == BuffKind.Freeze || b.Kind == BuffKind.Paralyze || b.Kind == BuffKind.Stun || b.Kind == BuffKind.Slow;
                    if (b.Kind == BuffKind.Freeze) tint = new Color(0.6f, 0.9f, 1f);
                    else if (b.Kind == BuffKind.Paralyze) tint = new Color(1f, 1f, 0.55f);
                    else if (b.Kind == BuffKind.Stun) tint = new Color(0.75f, 0.75f, 0.75f);
                    else if (b.Kind == BuffKind.Burn && tint == Color.white) tint = new Color(1f, 0.75f, 0.55f);
                    else if (b.Kind == BuffKind.Slow && tint == Color.white) tint = new Color(0.8f, 0.9f, 1f);
                }
                if (controlled && uv.ControlMark == null)
                {
                    uv.ControlMark = MakeSr("Control", SpriteLib.Icon("Hourglass"), SortFx - 37);
                    uv.ControlMark.transform.SetParent(uv.Go.transform, false);
                    uv.ControlMark.transform.localPosition = new Vector3(0.62f, 0.85f, 0f);
                    uv.ControlMark.transform.localScale = Vector3.one * 0.36f;
                }
                if (uv.ControlMark != null) uv.ControlMark.enabled = controlled;
                if (e.HitFlash > 0f) tint = new Color(1f, 0.55f, 0.55f);
                if (e.Retreating) tint.a = Mathf.Clamp01(1f - e.RetreatT * 0.6f);
                uv.Body.color = tint;
                float r = e.HpRatio;
                const float hpY = -0.2f;
                if (uv.EliteMark != null)
                {
                    uv.EliteMark.transform.localPosition = new Vector3(-0.59f, hpY, 0f);
                    uv.EliteMark.color = new Color(1f, 1f, 1f, tint.a);
                }
                bool showHp = r < 0.999f && !e.IsBoss && !e.Retreating;
                uv.HpBg.enabled = uv.HpFill.enabled = showHp;
                if (showHp) SetBar(uv.HpBg, uv.HpFill, e.Pos + new Vector2(0f, hpY), 0.8f, 0.1f, r, e.IsElite ? new Color(0.95f, 0.55f, 0.2f) : new Color(0.9f, 0.3f, 0.28f));
            }
            foreach (var id in gone) _enemies.Remove(id);
            for (int i = _dying.Count - 1; i >= 0; i--)
            {
                var uv = _dying[i];
                uv.Dying -= dt;
                float k = Mathf.Clamp01(uv.Dying / 0.35f);
                uv.Body.color = new Color(1f, 1f, 1f, k);
                uv.Body.transform.localScale *= 1f - dt * 1.5f;
                uv.HpBg.enabled = uv.HpFill.enabled = false;
                uv.Shadow.color = new Color(1f, 1f, 1f, k);
                if (uv.EliteMark != null) uv.EliteMark.enabled = false;
                if (uv.ControlMark != null) uv.ControlMark.enabled = false;
                if (uv.Dying <= 0f)
                {
                    UnityEngine.Object.Destroy(uv.Go);
                    _dying.RemoveAt(i);
                }
            }
        }

        void SyncProjectiles()
        {
            _seenProj.Clear();
            if (W != null)
            {
                foreach (var p in W.Projectiles)
                {
                    if (p.Move == "Fixed" || p.Move == "Instant" || p.Done) continue;
                    _seenProj.Add(p.Id);
                    if (!_proj.TryGetValue(p.Id, out var sr))
                    {
                        sr = Rent(SpriteLib.Fx(p.Def.Key) ?? SpriteLib.Fx("Glow"), SortFx);
                        _proj[p.Id] = sr;
                    }
                    var pos = p.Pos;
                    var dir = p.Dir;
                    if (p.Move == "Arc")
                    {
                        float total = Mathf.Max(0.5f, (p.TargetPos - p.Origin).magnitude);
                        float k = Mathf.Clamp01(p.Traveled / total);
                        pos += new Vector2(0f, Mathf.Sin(k * Mathf.PI) * total * 0.25f);
                        sr.transform.rotation = Quaternion.Euler(0f, 0f, -p.Life * 900f);
                    }
                    else
                    {
                        float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                        sr.transform.rotation = Quaternion.Euler(0f, 0f, ang);
                    }
                    sr.transform.position = pos;
                    float s = p.Def.Key == "PJ_MagicOrb" ? 0.75f : p.Def.Key.StartsWith("PJ_SwordWave") ? 1.2f : 1f;
                    sr.transform.localScale = Vector3.one * s * p.Scale;
                }
            }
            var dead = new List<int>();
            foreach (var kv in _proj) if (!_seenProj.Contains(kv.Key)) dead.Add(kv.Key);
            foreach (var id in dead) { Return(_proj[id]); _proj.Remove(id); }
        }

        // ------------------------------------------------------------------ events → fx

        void HandleEvents()
        {
            if (W == null) return;
            foreach (var ev in W.Events)
            {
                switch (ev.Kind)
                {
                    case FxKind.Damage:
                        if (ev.Key == "hero") { Sound.Play("Hurt", 0.6f, 0.25f); Haptics.Light(); }
                        else if (ev.Key != "burn") Sound.Play(ev.Crit ? "Crit" : "Hit", ev.Crit ? 0.6f : 0.35f, ev.Crit ? 0.08f : 0.06f);
                        if (ev.Key == "hero") FloatText?.Invoke(ev.Pos, "-" + ev.Value, new Color(1f, 0.35f, 0.3f), 15f);
                        else if (ev.Key == "burn") FloatText?.Invoke(ev.Pos, ev.Value.ToString(), new Color(1f, 0.6f, 0.2f), 10f);
                        else if (!ev.Crit && ev.EntityId > 0) NormalDamage?.Invoke(ev.EntityId, ev.Pos, Mathf.RoundToInt(ev.Value));
                        else FloatText?.Invoke(ev.Pos + new Vector2(UnityEngine.Random.Range(-0.2f, 0.2f), 0f), ev.Value.ToString(),
                            ev.Crit ? new Color(1f, 0.85f, 0.2f) : Color.white, ev.Crit ? 16f : 12f);
                        break;
                    case FxKind.Heal:
                        if (ev.Key == "hero") FloatText?.Invoke(ev.Pos, "+" + Mathf.RoundToInt(ev.Value), new Color(0.45f, 1f, 0.5f), 14f);
                        Spawn("PJ_Heal", ev.Pos + new Vector2(0f, 0.6f), 0.5f, 0.6f, 1f, new Vector2(0f, 1f));
                        break;
                    case FxKind.Repair:
                        FloatText?.Invoke(ev.Pos + new Vector2(0.6f, 0.9f), "+" + Mathf.RoundToInt(ev.Value), new Color(0.45f, 1f, 0.5f), 11f);
                        if (ev.Key != "medic") Spawn("PJ_Heal", ev.Pos + new Vector2(0f, 0.5f), 0.6f, 0.7f, 1.2f, new Vector2(0f, 0.8f));
                        else Spawn("Glow", ev.Pos + new Vector2(0f, 0.3f), 0.35f, 0.5f, 0.9f, Vector2.zero, new Color(0.5f, 1f, 0.6f, 0.8f));
                        break;
                    case FxKind.Hit:
                        HitFx(ev);
                        break;
                    case FxKind.Death:
                        Sound.Play("WolfDie", 0.45f, 0.07f);
                        Spawn("Glow", ev.Pos + new Vector2(0f, 0.5f), 0.3f, 0.5f, 1.6f, Vector2.zero, new Color(1f, 1f, 1f, 0.8f));
                        break;
                    case FxKind.Spawn:
                        break;
                    case FxKind.BossAppear:
                        Sound.Play("BossRoar", 1f, 1f);
                        Haptics.Heavy();
                        BossAppear?.Invoke(ev.Key, DB.UnitName(ev.Key));
                        Spawn("PJ_Shockwave", ev.Pos + new Vector2(0f, 1f), 0.6f, 0.5f, 4f, Vector2.zero, new Color(0.8f, 0.4f, 1f, 0.8f));
                        break;
                    case FxKind.BarricadeBuilt:
                        Sound.Play("FenceHit", 0.8f);
                        PlayCast("ShieldBuild", ev.Pos + Vector2.up * 0.65f, 0.55f, 1.8f);
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.1f), "바리케이드 설치!", new Color(0.6f, 0.85f, 1f), 12f);
                        break;
                    case FxKind.BarricadeBroken:
                        WallBroken?.Invoke();
                        Sound.Play("FenceBreak", 1f, 0.3f);
                        Haptics.Heavy();
                        for (int i = 0; i < 6; i++)
                            Spawn("Icon:Fence", ev.Pos + new Vector2(UnityEngine.Random.Range(-1f, 1f), 0.3f), 0.6f, 0.4f, 0.1f,
                                new Vector2(UnityEngine.Random.Range(-2f, 2f), UnityEngine.Random.Range(1f, 3f)));
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.2f), "울타리가 무너졌다!", new Color(1f, 0.45f, 0.4f), 13f);
                        break;
                    case FxKind.SlotBlocked:
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.6f), "칸 봉쇄!", new Color(0.8f, 0.55f, 1f), 12f);
                        break;
                    case FxKind.Roar:
                        Sound.Play("BossRoar", 0.8f, 0.8f);
                        Spawn("PJ_Shockwave", ev.Pos + new Vector2(0f, 1.2f), 0.6f, 1f, 7f, Vector2.zero, new Color(1f, 0.4f, 0.35f, 0.7f));
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 2.8f), "포효!", new Color(1f, 0.45f, 0.4f), 15f);
                        break;
                    case FxKind.Summon:
                        Sound.Play("Summon", 0.7f, 0.3f);
                        Spawn("PJ_Shockwave", ev.Pos + new Vector2(0f, 0.5f), 0.5f, 0.5f, 3f, Vector2.zero, new Color(0.5f, 0.3f, 0.7f, 0.8f));
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 2.8f), "무리 소환!", new Color(0.8f, 0.55f, 1f), 13f);
                        break;
                    case FxKind.Shockwave:
                        Spawn("PJ_Shockwave", ev.Pos, 0.4f, 0.3f, Mathf.Max(1f, ev.Radius * 2f), Vector2.zero, new Color(1f, 1f, 1f, 0.9f));
                        break;
                    case FxKind.Explosion:
                        Sound.Play(ev.Key == "PJ_Lightning" ? "Zap" : "Boom", 0.6f, 0.1f);
                        Spawn(ev.Key == "PJ_Lightning" ? "PJ_SmallBlast" : ev.Key == "PJ_Shockwave" ? "PJ_Shockwave" : "PJ_Explosion",
                            ev.Pos + new Vector2(0f, 0.35f), 0.35f, 0.3f, Mathf.Max(0.8f, ev.Radius * 2f), Vector2.zero);
                        break;
                    case FxKind.Coin:
                        Sound.Play("Coin", 0.7f, 0.15f);
                        FloatText?.Invoke(ev.Pos, "양털 +" + ev.Value, new Color(1f, 0.85f, 0.3f), 13f);
                        break;
                    case FxKind.MinionSkill:
                        PlayMinionSkill(ev);
                        break;
                    case FxKind.Ability:
                        Sound.Play("HeroAbility", 0.88f, 0.18f, 0.015f);
                        if (ev.Key == "BarricadeRepair" && W.Barricades.Count > 0)
                            PlayCast("CarpenterRepair", W.Barricades[0].Pos + Vector2.up * 0.7f, 0.55f, 1.6f);
                        break;
                }
            }
            W.Events.Clear();
        }

        void PlayCast(string key, Vector2 pos, float duration, float scale)
        {
            var frames = SpriteLib.CastFrames(key);
            if (frames == null) return;
            SpawnSprite(frames[0], pos, duration, scale, scale, Vector2.zero, Color.white, false, frames);
        }

        void PlayMinionSkill(BattleEvent ev)
        {
            var pos = ev.Pos + Vector2.up * 0.65f;
            var direction = (S.Map.Eval(0f) - ev.Pos).normalized;
            string sprite;
            switch (ev.Key)
            {
                case "Sword": sprite = "PJ_SwordWave"; break;
                case "Bow": sprite = "PJ_Arrow"; break;
                case "Gun": sprite = "PJ_SmallBlast"; break;
                case "Medic": sprite = "PJ_Heal"; break;
                case "Mage": sprite = "PJ_MagicOrb"; break;
                default: return;
            }
            var mark = SpawnSprite(SpriteLib.Fx(sprite), pos, 0.26f, 0.4f, 0.75f,
                direction * 0.8f, Color.white, false);
            if (ev.Key == "Bow" || ev.Key == "Sword")
                mark.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);
        }

        void HitFx(BattleEvent ev)
        {
            switch (ev.Key)
            {
                case "PJ_Lightning":
                {
                    var s = Spawn("PJ_Lightning", ev.Pos + new Vector2(0f, 0.8f), 0.25f, 1f, 1f, Vector2.zero);
                    s.transform.localScale = new Vector3(0.9f, 1.4f, 1f);
                    Spawn("Hit", ev.Pos + new Vector2(0f, 0.3f), 0.2f, 0.4f, 0.9f, Vector2.zero, new Color(1f, 1f, 0.5f));
                    break;
                }
                case "PJ_Ice":
                    Sound.Play("Ice", 0.5f, 0.1f);
                    Spawn("PJ_Ice", ev.Pos + new Vector2(0f, 0.45f), 0.8f, 0.8f, 1f, Vector2.zero, new Color(1f, 1f, 1f, 0.9f));
                    break;
                case "PJ_Explosion":
                case "PJ_SmallBlast":
                    Spawn(ev.Key, ev.Pos + new Vector2(0f, 0.35f), 0.3f, 0.3f, Mathf.Max(0.8f, ev.Radius * 2f + 0.6f), Vector2.zero);
                    break;
                case "PJ_Shockwave":
                    Spawn("PJ_Shockwave", ev.Pos + new Vector2(0f, 0.2f), 0.35f, 0.3f, 2.2f, Vector2.zero);
                    break;
                case "PJ_HeroSlash":
                    if (ev.Value > 1.5f)
                    {
                        PlayCast("CaptainSlash", ev.Pos + Vector2.up * 0.65f, 0.36f, ev.Value);
                        FloatText?.Invoke(ev.Pos + new Vector2(0f, 1.9f), "강타!", new Color(1f, 0.85f, 0.3f), 14f);
                    }
                    else Spawn("Hit", ev.Pos + new Vector2(0f, 0.4f), 0.15f, 0.3f, 0.6f, Vector2.zero);
                    break;
                case "PJ_MagicOrb":
                    Spawn("Glow", ev.Pos + new Vector2(0f, 0.35f), 0.3f, 0.5f, Mathf.Max(1f, ev.Radius * 2f), Vector2.zero, new Color(0.8f, 0.5f, 1f, 0.8f));
                    break;
                case "PJ_ShieldBash":
                    Spawn("PJ_ShieldBash", ev.Pos + new Vector2(0f, 0.4f), 0.2f, 0.4f, 0.9f, Vector2.zero);
                    break;
                default:
                    Spawn("Hit", ev.Pos + new Vector2(0f, 0.4f), 0.15f, 0.3f, 0.6f, Vector2.zero);
                    break;
            }
        }

        SpriteRenderer Spawn(string key, Vector2 pos, float dur, float s0, float s1, Vector2 vel, Color? color = null)
        {
            var sprite = key.StartsWith("Icon:") ? SpriteLib.Icon(key.Substring(5)) : SpriteLib.Fx(key);
            return SpawnSprite(sprite, pos, dur, s0, s1, vel, color);
        }

        SpriteRenderer SpawnSprite(Sprite sprite, Vector2 pos, float dur, float s0, float s1, Vector2 vel, Color? color = null, bool gravity = true, Sprite[] frames = null)
        {
            var sr = Rent(sprite, SortFx + 1);
            sr.transform.position = pos;
            var c = color ?? Color.white;
            sr.color = c;
            _fx.Add(new FxV { Sr = sr, Life = 0f, Dur = dur, Scale0 = Vector3.one * s0, Scale1 = Vector3.one * s1, C0 = c, Vel = vel, Gravity = gravity, Frames = frames });
            sr.transform.localScale = Vector3.one * s0;
            return sr;
        }

        /// <summary>출현 직전 경고 — 길 입구에 빨간 화살표 (전투 기획서 p.04).</summary>
        void WarnSpawn()
        {
            var map = S.Map;
            var dir = map.Tangent(0f);
            var pos = map.Eval(0.35f) + new Vector2(0f, 0.45f);
            for (int i = 0; i < 2; i++)
            {
                var a = SpawnSprite(SpriteLib.Icon("ArrowDown"), pos + dir * (0.45f * i), 0.9f, 0.42f, 0.55f, dir * 0.35f, new Color(1f, 0.25f, 0.2f, 1f - i * 0.35f), false);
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
                float k = Mathf.Clamp01(f.Life / f.Dur);
                if (f.Frames != null) f.Sr.sprite = f.Frames[Mathf.Min((int)(k * f.Frames.Length), f.Frames.Length - 1)];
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
        public void PlayMerge(MergeInfo mi)
        {
            if (mi.FromSlots != null && mi.Result != null && mi.ResultSlot >= 0 && mi.ResultSlot < _slots.Length)
            {
                var target = _slots[mi.ResultSlot].Pos;
                var sprite = SpriteLib.Unit(mi.Result.UnitKey);
                float sc = RunState.StarScale(Mathf.Max(1, mi.Result.Star - 1)) * mi.Result.Def.Scale * MinionVisual;
                const float dur = 0.32f;
                foreach (var from in mi.FromSlots)
                {
                    if (from == mi.ResultSlot || from < 0 || from >= _slots.Length) continue;
                    var start = _slots[from].Pos;
                    var g = SpawnSprite(sprite, start, dur, sc, sc * 0.45f, (target - start) / dur, new Color(1f, 1f, 0.75f, 0.95f), false);
                    g.flipX = start.x > 0f;
                    g.sortingOrder = SortFx - 2;
                    SpawnSprite(SpriteLib.Fx("Glow"), start + new Vector2(0f, 0.5f), 0.3f, 1.4f, 0.4f, Vector2.zero, new Color(1f, 1f, 0.6f, 0.8f), false);
                }
            }
            PlayMerge(mi.ResultSlot);
        }

        public void PlayMerge(int slot)
        {
            if (slot < 0 || slot >= _slots.Length) return;
            var sv = _slots[slot];
            sv.MergeFlash = 0.6f;
            sv.Pop = 0.35f;
            Spawn("PJ_ShieldBash", sv.Pos + new Vector2(0f, 0.6f), 0.45f, 0.4f, 2.6f, Vector2.zero, new Color(1f, 1f, 0.8f));
            FloatText?.Invoke(sv.Pos + new Vector2(0f, 1.9f), $"★{Mathf.Max(1, (S.Board.Slots[slot]?.Star ?? 2) - 1)} → ★{S.Board.Slots[slot]?.Star ?? 2}", new Color(1f, 0.9f, 0.35f), 16f);
        }

        public void PlaySummon(int slot)
        {
            if (slot < 0 || slot >= _slots.Length) return;
            var sv = _slots[slot];
            sv.Pop = 0.35f;
            sv.MergeFlash = 0.4f;
            Spawn("Glow", sv.Pos + new Vector2(0f, 0.6f), 0.5f, 0.5f, 2.2f, Vector2.zero, new Color(1f, 1f, 0.7f, 0.9f));
        }

        public Vector2 SlotWorld(int slot) => _slots[slot].Pos;
        public bool SlotUsable(int slot) => slot >= 0 && slot < _slots.Length && S.Board.IsUsable(slot);

        // ------------------------------------------------------------------ input

        public void SlotDown(int slot)
        {
            if (ReplaceMode) return;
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
