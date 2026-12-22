using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.UI;

namespace WoollyDefense.Tests
{
    public sealed class ForgeUiTests
    {
        [TestCase("10001_Captain", 318)]
        [TestCase("10002_Shield", 302)]
        [TestCase("10003_Carpenter", 291)]
        [TestCase("10004_MeeNecro", 284)]
        [TestCase("10005_BlackMeadow", 232)]
        [TestCase("10006_MeeSnow", 271)]
        [TestCase("10007_SporeKeeper", 289)]
        public void HeroFeetStayCenteredDuringLevelUp(string key, int footX)
        {
            var row = new GameObject("row", typeof(RectTransform));
            try
            {
                var pic = UIK.Node("hero", row.transform);
                GrowthFx.PlaceHero(pic, key);
                foreach (float scale in new[] { .84f, 1f, 1.06f })
                {
                    pic.localScale = Vector3.one * scale;
                    var foot = pic.rect.min + new Vector2(footX, 13) * (174f / 520f);
                    var pos = pic.TransformPoint(foot);
                    Assert.AreEqual(0f, pos.x, .01f);
                    Assert.AreEqual(-64f, pos.y, .01f);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(row); }
        }

        [Test] public void CurrencyDeliveryCannotOverwriteNewerSpending()
        {
            var go = new GameObject("gold", typeof(RectTransform), typeof(Text));
            try
            {
                var label = go.GetComponent<Text>();
                var count = new UICounter(label, n => n.ToString());
                int pulses = 0;
                count.Set(10);
                var first = count.OnArrival(20, () => pulses++);
                count.Set(20);
                count.Tick(1f);
                Assert.AreEqual("10", label.text);
                count.Set(6);
                count.Tick(1f);
                first();
                count.Tick(1f);
                Assert.AreEqual("6", label.text);
                Assert.AreEqual(0, pulses);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test] public void EveryUiRecipeHasItsOwnTimedTransparentSheet()
        {
            var sheets = new HashSet<Texture2D>();
            foreach (UiCue id in Enum.GetValues(typeof(UiCue)))
            {
                var clip = Resources.Load<ForgeUiClip>(ForgeUiClip.Key(id));
                Assert.IsNotNull(clip, id.ToString());
                Assert.IsNotNull(clip.sheet);
                Assert.IsTrue(sheets.Add(clip.sheet), id.ToString());
                Assert.AreEqual(FilterMode.Bilinear, clip.sheet.filterMode);
                Assert.Greater(clip.Duration, .1f);
                int n = clip.rows * clip.columns;
                Assert.GreaterOrEqual(n, 12);
                Assert.AreEqual(0, clip.sheet.width % clip.columns);
                Assert.AreEqual(0, clip.sheet.height % clip.rows);
                var unique = new HashSet<Rect>();
                for (int i = 0; i < n; i++)
                {
                    var uv = clip.Frame(clip.Duration * (i + .5f) / n);
                    Assert.IsTrue(unique.Add(uv));
                    Assert.That(uv.xMin, Is.GreaterThanOrEqualTo(-.0001f));
                    Assert.That(uv.yMin, Is.GreaterThanOrEqualTo(-.0001f));
                    Assert.That(uv.xMax, Is.LessThanOrEqualTo(1.0001f));
                    Assert.That(uv.yMax, Is.LessThanOrEqualTo(1.0001f));
                }
                Assert.AreEqual(clip.Frame(clip.Duration), clip.Frame(clip.Duration * 2f));
            }
            Assert.GreaterOrEqual(sheets.Count, 30);
        }

        [Test] public void JournalKeepsRichTextAndOnlyRevealsCompleteQuads()
        {
            var go = new GameObject("Sentence", typeof(RectTransform), typeof(Text), typeof(JournalInk));
            try
            {
                var text = go.GetComponent<Text>();
                const string original = "<color=#ffc879>보상</color>\n두 줄";
                text.text = original;
                var ink = go.GetComponent<JournalInk>();
                using (var mesh = new VertexHelper())
                {
                    for (int i = 0; i < 16; i++) mesh.AddVert(new Vector3(i, i % 2), Color.white, Vector2.zero);
                    ink.Write(.5f);
                    ink.ModifyMesh(mesh);
                    var v = new UIVertex();
                    for (int i = 0; i < 16; i++)
                    {
                        mesh.PopulateUIVertex(ref v, i);
                        Assert.AreEqual(i < 8 ? 255 : 0, (int)v.color.a);
                    }
                    ink.Write(1f);
                    Assert.IsTrue(ink.Finished);
                    Assert.AreEqual(original, text.text);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test] public void JournalTypingHasThreeShortTakes()
        {
            for (int i = 1; i <= 3; i++)
            {
                var clip = Resources.Load<AudioClip>("Audio/JournalTap" + i);
                Assert.IsNotNull(clip);
                Assert.That(clip.length, Is.InRange(.03f,.1f));
            }
        }
    }
}
