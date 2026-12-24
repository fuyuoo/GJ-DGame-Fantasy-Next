using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// #436 明星日程跨列检查（spec #434「配置」）：Luban 的 ref 管不到的列间关系。
    /// 选项文本、应援色、高光与选色音效跟着选项逐项对应；每个日程都有结算镜头，各模板的窗口要找的镜头都配了。
    /// 生产 Binary 必须通过；受控配置的三种错误各报到表、行、主键与列。
    /// </summary>
    public class StarScheduleConfigTests
    {
        // 窗口按阶段取镜头的背景、音效和文字（StarScheduleUI 的 Shot 调用与换镜头跳转），缺了会在演出中途找不到镜头。
        private static readonly Dictionary<MergeScheduleTemplate, MergeShotStage[]> RequiredStages = new()
        {
            [MergeScheduleTemplate.Concert] = new[]
            {
                MergeShotStage.Backstage, MergeShotStage.Huddle, MergeShotStage.Choose, MergeShotStage.Ignite,
                MergeShotStage.Stage, MergeShotStage.Intro, MergeShotStage.Camera
            },
            [MergeScheduleTemplate.Toast] = new[] { MergeShotStage.Cafe, MergeShotStage.Toast, MergeShotStage.Clink, MergeShotStage.Cheers },
            [MergeScheduleTemplate.Signing] = new[]
            {
                MergeShotStage.Terrace, MergeShotStage.Sign, MergeShotStage.Pen, MergeShotStage.Flower, MergeShotStage.Selfie
            },
            [MergeScheduleTemplate.Campaign] = new[]
            {
                MergeShotStage.Shop, MergeShotStage.Fitting, MergeShotStage.Bottle, MergeShotStage.Mist, MergeShotStage.Campaign
            },
            [MergeScheduleTemplate.FanMeeting] = new[]
            {
                MergeShotStage.Welcome, MergeShotStage.Sign, MergeShotStage.Pen, MergeShotStage.Flower, MergeShotStage.Selfie,
                MergeShotStage.Stage
            },
            [MergeScheduleTemplate.EncoreConcert] = new[]
            {
                MergeShotStage.Training, MergeShotStage.Huddle, MergeShotStage.SideStage, MergeShotStage.LightUp, MergeShotStage.Chorus,
                MergeShotStage.Selfie, MergeShotStage.Stage
            },
        };

        // 首演和演唱会按选项给应援棒着色，品牌日按选项试色，都逐项取 Tones、Lights 与选色音效；演唱会的应援棒另取 Deeps。
        private static readonly MergeScheduleTemplate[] PerChoicePalette =
            { MergeScheduleTemplate.Concert, MergeScheduleTemplate.Campaign, MergeScheduleTemplate.EncoreConcert };

        [Test]
        public void StarScheduleConfigProductionPassesCrossColumnChecks()
        {
            var schedules = new TbMergeScheduleConfig(Binary("tbmergescheduleconfig")).dataList;
            var shots = new TbMergeShotConfig(Binary("tbmergeshotconfig")).dataList;
            Assert.That(schedules, Is.Not.Empty, "有明星日程");
            Assert.That(Check(schedules, shots), Is.Empty);
        }

        [Test]
        public void StarScheduleConfigControlledRowsPass()
        {
            var (schedules, shots) = Controlled();
            Assert.That(Check(schedules, shots), Is.Empty);
        }

        [Test]
        public void StarScheduleConfigReportsTonesShorterThanChoices()
        {
            var (schedules, shots) = Controlled();
            schedules[0].Tones.RemoveAt(2);
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 1 行（Id=11） Tones 有 2 项，应与 Choices 的 3 项等长"
            }));
        }

        [Test]
        public void StarScheduleConfigReportsMissingResultShot()
        {
            var (schedules, shots) = Controlled();
            shots.RemoveAll(shot => shot.ScheduleId == 12 && shot.Stage == MergeShotStage.Result);
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 2 行（Id=12） 缺 Result 镜头（TbMergeShotConfig）"
            }));
        }

        [Test]
        public void StarScheduleConfigReportsSigningWithoutSignShot()
        {
            var (schedules, shots) = Controlled();
            shots.RemoveAll(shot => shot.ScheduleId == 13 && shot.Stage == MergeShotStage.Sign);
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 3 行（Id=13） Signing 模板缺 Sign 镜头（TbMergeShotConfig）"
            }));
        }

        [Test]
        public void StarScheduleConfigReportsEachMissingShotOfTheLastTwoShows(
            [Values(MergeScheduleTemplate.FanMeeting, MergeScheduleTemplate.EncoreConcert)] MergeScheduleTemplate template)
        {
            foreach (var stage in RequiredStages[template])
            {
                var (schedules, shots) = Controlled();
                int index = schedules.FindIndex(row => row.Template == template), id = schedules[index].Id;
                shots.RemoveAll(shot => shot.ScheduleId == id && shot.Stage == stage);
                Assert.That(Check(schedules, shots), Is.EqualTo(new[]
                {
                    $"TbMergeScheduleConfig 第 {index + 1} 行（Id={id}） {template} 模板缺 {stage} 镜头（TbMergeShotConfig）"
                }));
            }
        }

        [Test]
        public void StarScheduleConfigReportsEncoreColorsShorterThanChoices()
        {
            var (schedules, shots) = Controlled();
            schedules[5].Tones.RemoveAt(0);
            schedules[5].Lights.RemoveAt(0);
            schedules[5].Deeps.Clear();
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 6 行（Id=16） Tones 有 2 项，应与 Choices 的 3 项等长",
                "TbMergeScheduleConfig 第 6 行（Id=16） Lights 有 2 项，应与 Choices 的 3 项等长",
                "TbMergeScheduleConfig 第 6 行（Id=16） Deeps 有 0 项，应与 Choices 的 3 项等长"
            }));
        }

        [Test]
        public void StarScheduleConfigReportsInkAreaWithoutPrintArea()
        {
            var (schedules, shots) = Controlled();
            schedules[2].InkPrintAreas.RemoveAt(1);
            schedules[4].InkAreas.Clear();
            schedules[4].InkPrintAreas.Clear();
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 3 行（Id=13） InkAreas 有 2 项、InkPrintAreas 有 1 项，签名日至少一项且逐项对应",
                "TbMergeScheduleConfig 第 5 行（Id=15） InkAreas 有 0 项、InkPrintAreas 有 0 项，签名日至少一项且逐项对应"
            }));
        }

        [Test]
        public void StarScheduleConfigReportsInkLayersWithoutWidths()
        {
            var (schedules, shots) = Controlled();
            schedules[2].InkWidths.RemoveAt(0);
            schedules[4].InkPrintTones.Clear();
            schedules[4].InkPrintWidths.Clear();
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 3 行（Id=13） InkTones 有 2 项、InkWidths 有 1 项，签名日至少一项且逐项对应",
                "TbMergeScheduleConfig 第 5 行（Id=15） InkPrintTones 有 0 项、InkPrintWidths 有 0 项，签名日至少一项且逐项对应"
            }));
        }

        /// <summary>照片上的笔迹按表里的颜色、粗细由外到内叠画：横笔取竖向粗细，竖笔取横向粗细。</summary>
        [TestCase(10f, 6f, 4f, 2f)]
        [TestCase(6f, 10f, 2f, 4f)]
        public void StarScheduleInkPrintsConfiguredLayers(float outerX, float outerY, float innerX, float innerY)
        {
            var row = Schedule(13, MergeScheduleTemplate.Signing, 1, false, 1);
            row.InkPrintAreas = new List<Vector4> { new(20, 20, 400, 260) };
            row.InkPrintTones = new List<string> { "FF0000", "0000FF" };
            row.InkPrintWidths = new List<Vector2> { new(outerX, outerY), new(innerX, innerY) };
            var across = new ScheduleInk.Stroke(0);
            across.Points.AddRange(new ScheduleInk.Point[] { new(50, 100), new(350, 100) });
            var down = new ScheduleInk.Stroke(0);
            down.Points.AddRange(new ScheduleInk.Point[] { new(200, 130), new(200, 240) });
            var photo = new Texture2D(440, 300, TextureFormat.RGBA32, false);
            try
            {
                photo.SetPixels32(Enumerable.Repeat(new Color32(255, 255, 255, 255), 440 * 300).ToArray());
                GameLogic.StarSigningPrint.Apply(photo, ScheduleInk.Create(new List<ScheduleInk.Stroke> { across, down }), row);
                var pixels = photo.GetPixels32();
                Color32 red = Color.red, blue = Color.blue;
                Color32 At(int x, int y) => pixels[(299 - y) * 440 + x];
                int Column(Color32 color) => Enumerable.Range(0, 300).Count(y => At(100, y).Equals(color));
                int Line(Color32 color) => Enumerable.Range(0, 440).Count(x => At(x, 200).Equals(color));
                // 笔尖盖住圆心像素和两侧各半个粗细。
                Assert.That(new[] { Column(red) + Column(blue), Column(blue) }, Is.EqualTo(new[] { (int)outerY + 1, (int)innerY + 1 }), "横笔");
                Assert.That(new[] { Line(red) + Line(blue), Line(blue) }, Is.EqualTo(new[] { (int)outerX + 1, (int)innerX + 1 }), "竖笔");
            }
            finally
            {
                Object.DestroyImmediate(photo);
            }
        }

        /// <summary>见面会照片的笔迹边缘按盖住的比例混色：一笔横线各层盖住的高度合起来就是表里的竖向粗细，边上有半透明的过渡（#565）。</summary>
        [TestCase(10.6f, 3.2f)]
        [TestCase(7.4f, 4.8f)]
        public void StarScheduleFanMeetingInkHasSmoothEdges(float outer, float inner)
        {
            var row = Schedule(15, MergeScheduleTemplate.FanMeeting, 1, false, 1);
            row.InkPrintAreas = new List<Vector4> { new(20, 20, 400, 260) };
            row.InkPrintTones = new List<string> { "FF0000", "0000FF" };
            row.InkPrintWidths = new List<Vector2> { new(9, outer), new(3, inner) };
            var across = new ScheduleInk.Stroke(0);
            across.Points.AddRange(new ScheduleInk.Point[] { new(50, 100), new(350, 100) });
            var photo = new Texture2D(440, 300, TextureFormat.RGBA32, false);
            try
            {
                photo.SetPixels32(Enumerable.Repeat(new Color32(255, 255, 255, 255), 440 * 300).ToArray());
                GameLogic.StarSigningPrint.Apply(photo, ScheduleInk.Create(new List<ScheduleInk.Stroke> { across }), row);
                var pixels = photo.GetPixels32();
                var column = Enumerable.Range(0, 300).Select(y => pixels[y * 440 + 200]).ToArray();
                // 白底盖红、再盖蓝：绿色少掉的是外层，红色少掉的是内层。
                Assert.That(column.Sum(color => 1 - color.g / 255f), Is.EqualTo(outer).Within(.05f), "外层粗细");
                Assert.That(column.Sum(color => 1 - color.r / 255f), Is.EqualTo(inner).Within(.05f), "内层粗细");
                Assert.That(column.Any(color => color.g is > 0 and < 255), Is.True, "边缘有过渡色");
            }
            finally
            {
                Object.DestroyImmediate(photo);
            }
        }

        private static List<string> Check(IReadOnlyList<MergeScheduleConfig> schedules, IReadOnlyList<MergeShotConfig> shots)
        {
            var errors = new List<string>();
            for (int i = 0; i < schedules.Count; i++)
            {
                var row = schedules[i];
                string at = $"TbMergeScheduleConfig 第 {i + 1} 行（Id={row.Id}）";
                int choices = row.Choices.Count;
                bool perChoice = PerChoicePalette.Contains(row.Template);
                void Column(string name, int count, bool required)
                {
                    if (count == choices || count == 0 && !required) return;
                    errors.Add($"{at} {name} 有 {count} 项，应与 Choices 的 {choices} 项等长");
                }
                Column("NameTextIds", row.NameTextIds.Count, true);
                Column("Tones", row.Tones.Count, perChoice);
                Column("Lights", row.Lights.Count, perChoice);
                Column("Deeps", row.Deeps.Count, row.Template == MergeScheduleTemplate.EncoreConcert);
                Column("Tunes", row.Tunes.Count, perChoice);
                void InkPair(string name, int count, string other, int others)
                {
                    if (!row.RequiresInk || count > 0 && count == others) return;
                    errors.Add($"{at} {name} 有 {count} 项、{other} 有 {others} 项，签名日至少一项且逐项对应");
                }
                InkPair("InkAreas", row.InkAreas.Count, "InkPrintAreas", row.InkPrintAreas.Count);
                InkPair("InkTones", row.InkTones.Count, "InkWidths", row.InkWidths.Count);
                InkPair("InkPrintTones", row.InkPrintTones.Count, "InkPrintWidths", row.InkPrintWidths.Count);

                var stages = shots.Where(shot => shot.ScheduleId == row.Id).Select(shot => shot.Stage).ToHashSet();
                if (!stages.Contains(MergeShotStage.Result))
                    errors.Add($"{at} 缺 Result 镜头（TbMergeShotConfig）");
                foreach (var stage in RequiredStages[row.Template].Where(stage => !stages.Contains(stage)))
                    errors.Add($"{at} {row.Template} 模板缺 {stage} 镜头（TbMergeShotConfig）");
            }
            return errors;
        }

        /// <summary>六个模板各一行：首演、品牌日与演唱会三选项，碰杯、签售与见面会单选项不配色；签售两个签名区、见面会一个；每行配齐结算镜头和模板所需镜头。</summary>
        private static (List<MergeScheduleConfig>, List<MergeShotConfig>) Controlled()
        {
            var schedules = new List<MergeScheduleConfig>
            {
                Schedule(11, MergeScheduleTemplate.Concert, 3, true),
                Schedule(12, MergeScheduleTemplate.Toast, 1, false),
                Schedule(13, MergeScheduleTemplate.Signing, 1, false, 2),
                Schedule(14, MergeScheduleTemplate.Campaign, 3, true),
                Schedule(15, MergeScheduleTemplate.FanMeeting, 1, false, 1),
                Schedule(16, MergeScheduleTemplate.EncoreConcert, 3, true),
            };
            var shots = new List<MergeShotConfig>();
            foreach (var row in schedules)
                foreach (var stage in RequiredStages[row.Template].Append(MergeShotStage.Result))
                    shots.Add(new MergeShotConfig { Id = shots.Count + 1, ScheduleId = row.Id, Stage = stage });
            return (schedules, shots);
        }

        private static MergeScheduleConfig Schedule(int id, MergeScheduleTemplate template, int choices, bool palette, int inkAreas = 0)
        {
            var options = Enumerable.Range(1, choices).ToList();
            List<T> PerChoice<T>(System.Func<int, T> value) => palette ? options.Select(value).ToList() : new List<T>();
            return new MergeScheduleConfig
            {
                Id = id, Template = template, Choices = options,
                NameTextIds = options.Select(option => 90000 + option).ToList(),
                Tones = PerChoice(option => "FF000" + option), Lights = PerChoice(option => "00FF0" + option),
                Deeps = template == MergeScheduleTemplate.EncoreConcert ? PerChoice(option => "0000F" + option) : new List<string>(),
                Tunes = PerChoice(option => 80000 + option), RequiresInk = inkAreas > 0,
                InkAreas = Enumerable.Repeat(new Vector4(0, 0, 400, 260), inkAreas).ToList(),
                InkPrintAreas = Enumerable.Repeat(new Vector4(0, 0, 200, 130), inkAreas).ToList(),
                InkTones = new List<string> { "984318", "FFE78C" }, InkWidths = new List<float> { 18, 4 },
                InkPrintTones = new List<string> { "984318", "FFE78C" },
                InkPrintWidths = new List<Vector2> { new(8, 6), new(2, 2) },
            };
        }

        private static ByteBuf Binary(string table)
            => new ByteBuf(File.ReadAllBytes(Path.Combine(Application.dataPath, $"BundleAssets/Configs/Binary/{table}.bytes")));
    }
}
