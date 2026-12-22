using UnityEngine;
using UnityEngine.UI;

namespace WoollyDefense.UI
{
    public partial class InGameScreen
    {
        // 아래 시간 및 큰 타격 기준은 연출 제안값. 현재 HP와 남은 초는 즉시 갱신한다.
        Image _bossFrame, _bossTrail;
        float _bossRatio = -1f, _damageDelay, _shockCooldown, _warningTime;
        int _warnSecond;

        void RefreshBossDamage(float ratio, int second)
        {
            bool first = _bossRatio < 0f;
            var fill = new Vector2(ratio, 1f);
            _bossFill.rectTransform.anchorMax = fill;
            if (first || !ForgeUi.Enabled || ratio > _bossRatio)
            {
                _bossTrail.rectTransform.anchorMax = fill;
                _damageDelay = _shockCooldown = 0f;
                if (first) _warnSecond = 0;
            }
            else if (ratio < _bossRatio)
            {
                // 연타 시 매 타격마다 홀드가 연장되지 않게 한다.
                if (_bossTrail.rectTransform.anchorMax.x <= _bossRatio + .001f)
                    _damageDelay = .13f;
                if (_bossRatio - ratio >= .035f && _shockCooldown <= 0f)
                {
                    ForgeUi.Play(_bossBar, UiCue.Link, 74f, 30f, y: -7f,
                        anchor: new Vector2(Mathf.Clamp(ratio, .08f, .92f), .5f));
                    _bossText.transform.SetAsLastSibling();
                    _shockCooldown = .18f;
                }
            }
            _bossRatio = ratio;
            bool danger = second > 0 && second <= 3;
            if (!danger || !ForgeUi.Enabled)
            {
                _warningTime = 0f;
                _bossFrame.color = danger ? Pal.Red : Pal.Outline;
                _bossBar.localScale = Vector3.one;
            }
            else if (_warnSecond != second)
            {
                _warningTime = .30f;
                ForgeUi.Play(_bossBar, UiCue.Quill, 32f, x: -3f, anchor: new Vector2(1f, .5f),
                    color: Pal.Hex("ff9166"));
                _bossText.transform.SetAsLastSibling();
            }
            _warnSecond = second;
        }

        void TickBossDamage(float dt)
        {
            _shockCooldown -= dt;
            _damageDelay -= dt;
            var trail = _bossTrail.rectTransform;
            if (_damageDelay <= 0f && trail.anchorMax.x > _bossRatio)
                trail.anchorMax = new Vector2(Mathf.MoveTowards(trail.anchorMax.x, _bossRatio, dt * .64f), 1f);
            if (_warningTime <= 0f) return;
            _warningTime = Mathf.Max(0f, _warningTime - dt);
            float beat = Mathf.Sin(Mathf.PI * _warningTime / .30f);
            _bossFrame.color = Color.Lerp(Pal.Red, Pal.Hex("ffe78a"), beat);
            _bossBar.localScale = Vector3.one * (1f + .048f * beat);
        }

        void ShowRevival()
        {
            if (!ForgeUi.Enabled) return;
            Vector2 at = WorldToLocal(RC.S.Map.Hero);
            ForgeUi.Play(_floatLayer, UiCue.Deck, 128f, 56f, x: at.x, y: at.y);
            ForgeUi.Play(_floatLayer, UiCue.Level, 92f, 104f, x: at.x, y: at.y + 29f,
                symmetric: true, color: new Color(1f, 1f, 1f, .83f));
            ForgeUi.Play(_floatLayer, UiCue.Victory, 159f, 106f, delay: .075f,
                x: at.x, y: at.y + 14f, travel: Vector2.up * 22f, color: Pal.Hex("ffed99"));
        }
    }
}
