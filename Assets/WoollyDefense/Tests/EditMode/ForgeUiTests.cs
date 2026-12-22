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
