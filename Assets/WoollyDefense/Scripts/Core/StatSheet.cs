using System;
using System.Collections.Generic;

namespace WoollyDefense
{
    /// <summary>
    /// 스탯 가산 묶음. add = 고정값(테이블 단위 그대로), rate = 만분율 합.
    /// Percent 표기 스탯(치명타 · 행운 등)은 Add / Rate 구분 없이 add 에 만분율 포인트로 더한다.
    /// </summary>
    [Serializable]
    public class StatSheet
    {
        public readonly float[] Add = new float[(int)StatKind.Count];
        public readonly float[] Rate = new float[(int)StatKind.Count];

        public void Clear()
        {
            Array.Clear(Add, 0, Add.Length);
            Array.Clear(Rate, 0, Rate.Length);
        }

        public void Apply(StatKind k, bool isRate, float value)
        {
            if (k == StatKind.Count) return;
            if (StatKindUtil.IsPercentPoint(k) || !isRate) Add[(int)k] += value;
            else Rate[(int)k] += value;
        }

        public void Apply(string statKey, string applyType, float value)
        {
            if (StatKindUtil.TryParse(statKey, out var k)) Apply(k, applyType == "Rate", value);
        }

        public void AddFrom(StatSheet o, float mul = 1f)
        {
            if (o == null) return;
            for (int i = 0; i < Add.Length; i++)
            {
                Add[i] += o.Add[i] * mul;
                Rate[i] += o.Rate[i] * mul;
            }
        }

        public void CopyFrom(StatSheet o)
        {
            Array.Copy(o.Add, Add, Add.Length);
            Array.Copy(o.Rate, Rate, Rate.Length);
        }

        public float A(StatKind k) => Add[(int)k];
        /// <summary>rate 를 배율 보너스(0.1 = +10%)로.</summary>
        public float R(StatKind k) => Rate[(int)k] / 10000f;

        /// <summary>(기본 + add) × (1 + rate)</summary>
        public float Final(StatKind k, float baseValue) => (baseValue + Add[(int)k]) * Math.Max(0f, 1f + R(k));
    }

    /// <summary>테스트 재현이 가능하도록 시드를 받는 난수.</summary>
    public class Rng
    {
        System.Random _r;
        public Rng(int seed) { _r = new System.Random(seed); }
        /// <summary>날마다 시드를 다시 정해, 런을 이어 할 때 같은 날은 같은 판정 · 이벤트가 나오게 한다.</summary>
        public void Reseed(int seed) { _r = new System.Random(seed); }
        public float Value => (float)_r.NextDouble();
        public int Range(int minInclusive, int maxExclusive) => _r.Next(minInclusive, maxExclusive);
        public float Range(float a, float b) => a + (b - a) * Value;
        /// <summary>만분율 확률 판정.</summary>
        public bool Chance(float rate10000) => rate10000 >= 10000f || (rate10000 > 0f && _r.Next(10000) < rate10000);

        public T Weighted<T>(IList<T> items, Func<T, float> weight)
        {
            float total = 0f;
            foreach (var it in items) total += Math.Max(0f, weight(it));
            if (items.Count == 0) return default;
            if (total <= 0f) return items[_r.Next(items.Count)];
            float roll = Value * total;
            foreach (var it in items)
            {
                roll -= Math.Max(0f, weight(it));
                if (roll < 0f) return it;
            }
            return items[items.Count - 1];
        }

        /// <summary>가중치로 서로 다른 n개를 뽑는다.</summary>
        public List<T> WeightedDistinct<T>(IList<T> items, Func<T, float> weight, int n)
        {
            var pool = new List<T>(items);
            var res = new List<T>();
            while (res.Count < n && pool.Count > 0)
            {
                var pick = Weighted(pool, weight);
                res.Add(pick);
                pool.Remove(pick);
            }
            return res;
        }

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _r.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
