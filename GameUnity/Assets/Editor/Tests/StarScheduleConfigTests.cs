using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// #436 明星日程跨列检查（spec #434「配置」）：Luban 的 ref 管不到的列间关系。
    /// 选项文本、应援色、高光与选色音效跟着选项逐项对应；每个日程都有结算镜头，各模板的窗口要找的镜头都配了，
    /// 镜头里会用到的图、配乐、声音和文字列都填了，靠时长离开的镜头时长大于 0（#562），分步文字、分步音效和后续音效的个数正好，大厅曲必填（#658）。
    /// 生产 Binary 必须通过；受控配置的每种错误都要报出具体位置。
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

        [System.Flags]
        private enum Columns
        {
            Image = 1, Music = 2, Sound = 4, Title = 8, Caption = 16, Line = 32, Note = 64, Action = 128, Alt = 256,
            LaterTitle = 512, LaterCaption = 1024
        }

        private static readonly (Columns Column, string Name, System.Func<MergeShotConfig, bool> Filled, System.Action<MergeShotConfig, int> Fill)[] ShotColumns =
        {
            (Columns.Image, "Image", shot => !string.IsNullOrEmpty(shot.Image), (shot, id) => shot.Image = id == 0 ? "" : "Art" + id),
            (Columns.Music, "Music", shot => shot.Music != 0, (shot, id) => shot.Music = id),
            (Columns.Sound, "Sound", shot => shot.Sound != 0, (shot, id) => shot.Sound = id),
            (Columns.Title, "TitleTextId", shot => shot.TitleTextId != 0, (shot, id) => shot.TitleTextId = id),
            (Columns.Caption, "CaptionTextId", shot => shot.CaptionTextId != 0, (shot, id) => shot.CaptionTextId = id),
            (Columns.Line, "LineTextId", shot => shot.LineTextId != 0, (shot, id) => shot.LineTextId = id),
            (Columns.Note, "NoteTextId", shot => shot.NoteTextId != 0, (shot, id) => shot.NoteTextId = id),
            (Columns.Action, "ActionTextId", shot => shot.ActionTextId != 0, (shot, id) => shot.ActionTextId = id),
            (Columns.Alt, "AltTextId", shot => shot.AltTextId != 0, (shot, id) => shot.AltTextId = id),
            (Columns.LaterTitle, "LaterTitleTextId", shot => shot.LaterTitleTextId != 0, (shot, id) => shot.LaterTitleTextId = id),
            (Columns.LaterCaption, "LaterCaptionTextId", shot => shot.LaterCaptionTextId != 0, (shot, id) => shot.LaterCaptionTextId = id),
        };

        // 窗口在这个阶段会用到、填 0 或留空就少图少声少字的列。不读的列（如花签镜头的标题）不列。
        // 结算六个模板都要配乐和快门声：结算的配乐也用于首演取景，读档直接进结算时只有它。
        private static readonly Dictionary<(MergeScheduleTemplate, MergeShotStage), Columns> RequiredColumns = new()
        {
            [(MergeScheduleTemplate.Concert, MergeShotStage.Backstage)] = Columns.Image | Columns.Music | Columns.Sound | Columns.Title | Columns.Caption | Columns.Line | Columns.Note,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Huddle)] = Columns.Image,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Choose)] = Columns.Image | Columns.Sound | Columns.Title | Columns.Note | Columns.Action,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Ignite)] = Columns.Music | Columns.Sound,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Stage)] = Columns.Image,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Intro)] = Columns.Image | Columns.Sound | Columns.Caption,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Solo)] = Columns.Image,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Duet)] = Columns.Image,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Live)] = Columns.Image | Columns.Sound,
            [(MergeScheduleTemplate.Concert, MergeShotStage.Camera)] = Columns.Image | Columns.Title | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.Toast, MergeShotStage.Closet)] = Columns.Image | Columns.Music | Columns.Sound,
            [(MergeScheduleTemplate.Toast, MergeShotStage.Cafe)] = Columns.Image | Columns.Sound | Columns.Caption,
            [(MergeScheduleTemplate.Toast, MergeShotStage.Chat)] = Columns.Image | Columns.Title | Columns.Caption,
            [(MergeScheduleTemplate.Toast, MergeShotStage.Toast)] = Columns.Image | Columns.Title | Columns.Caption | Columns.Action,
            [(MergeScheduleTemplate.Toast, MergeShotStage.Clink)] = Columns.Image,
            [(MergeScheduleTemplate.Toast, MergeShotStage.Cheers)] = Columns.Image | Columns.Sound,
            [(MergeScheduleTemplate.Signing, MergeShotStage.Terrace)] = Columns.Image | Columns.Music | Columns.Sound,
            [(MergeScheduleTemplate.Signing, MergeShotStage.Fan)] = Columns.Image | Columns.Sound | Columns.Title | Columns.LaterTitle | Columns.LaterCaption,
            [(MergeScheduleTemplate.Signing, MergeShotStage.Sign)] = Columns.Image | Columns.Sound | Columns.Caption | Columns.Action,
            [(MergeScheduleTemplate.Signing, MergeShotStage.Pen)] = Columns.Sound | Columns.Title | Columns.Caption | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.Signing, MergeShotStage.Flower)] = Columns.Image | Columns.Sound | Columns.Caption,
            [(MergeScheduleTemplate.Signing, MergeShotStage.Selfie)] = Columns.Sound | Columns.Title | Columns.Caption | Columns.Action,
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Shop)] = Columns.Image | Columns.Music | Columns.Sound,
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Reveal)] = Columns.Image | Columns.Sound | Columns.Caption | Columns.LaterTitle | Columns.LaterCaption,
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Fitting)] = Columns.Image | Columns.Sound | Columns.Title | Columns.Action,
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Bottle)] = Columns.Image | Columns.Sound | Columns.Caption | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Mist)] = Columns.Image | Columns.Sound,
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Campaign)] = Columns.Sound | Columns.Caption | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Welcome)] = Columns.Image | Columns.Music | Columns.Sound | Columns.Title | Columns.Line,
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Sign)] = Columns.Image | Columns.Sound | Columns.Title | Columns.Caption | Columns.Line | Columns.Action,
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Pen)] = Columns.Sound | Columns.Caption | Columns.Line | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Flower)] = Columns.Sound,
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Selfie)] = Columns.Sound | Columns.Title | Columns.Caption | Columns.Line | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Stage)] = Columns.Image,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Training)] = Columns.Image | Columns.Music | Columns.Sound | Columns.Title | Columns.Caption |
                Columns.Line | Columns.Note | Columns.Action | Columns.LaterTitle,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Huddle)] = Columns.Image,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.SideStage)] = Columns.Image | Columns.Music | Columns.Sound | Columns.Title | Columns.Line | Columns.Action,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.LightUp)] = Columns.Image | Columns.Music | Columns.Sound | Columns.Title,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Chorus)] = Columns.Image | Columns.Music | Columns.Sound | Columns.Title | Columns.Caption,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Selfie)] = Columns.Music | Columns.Sound | Columns.Title | Columns.Caption | Columns.Action | Columns.Alt,
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Stage)] = Columns.Image,
        };

        private static Columns Required(MergeScheduleTemplate template, MergeShotStage stage) =>
            stage == MergeShotStage.Result ? Columns.Music | Columns.Sound : RequiredColumns.GetValueOrDefault((template, stage));

        private static readonly (string Name, System.Func<MergeShotConfig, List<int>> Of)[] ShotLists =
        {
            ("StepTextIds", shot => shot.StepTextIds),
            ("StepSounds", shot => shot.StepSounds),
            ("LaterSounds", shot => shot.LaterSounds),
        };

        // 窗口按序号取的三列各要几项，先后同 ShotLists。没列的镜头不读，都应留空。结算六个模板都有闪光声和领奖声。
        private static readonly Dictionary<(MergeScheduleTemplate, MergeShotStage), int[]> ListCounts = new()
        {
            [(MergeScheduleTemplate.Concert, MergeShotStage.Ignite)] = new[] { 0, 0, 1 },
            [(MergeScheduleTemplate.Signing, MergeShotStage.Pen)] = new[] { 0, 0, 1 },
            [(MergeScheduleTemplate.Signing, MergeShotStage.Flower)] = new[] { 0, 0, 2 },
            [(MergeScheduleTemplate.Campaign, MergeShotStage.Mist)] = new[] { 0, 0, 1 },
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Welcome)] = new[] { 0, 0, 1 },
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Pen)] = new[] { 0, 0, 1 },
            [(MergeScheduleTemplate.FanMeeting, MergeShotStage.Flower)] = new[] { 0, 0, 1 },
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Training)] = new[] { StarScheduleUI.BEATS, StarScheduleUI.BEATS, 2 },
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.LightUp)] = new[] { StarScheduleUI.BEATS, 0, 0 },
            [(MergeScheduleTemplate.EncoreConcert, MergeShotStage.Chorus)] = new[] { StarScheduleUI.BEATS, StarScheduleUI.BEATS, 1 },
        };

        private static int[] Counts(MergeScheduleTemplate template, MergeShotStage stage) =>
            stage == MergeShotStage.Result ? new[] { 0, 0, 2 } : ListCounts.GetValueOrDefault((template, stage)) ?? new int[3];

        // 没有主按钮、演满 Duration 才离开的阶段（StarScheduleUI.OnUpdate 的换镜头跳转）：填 0 就停在原地，有的连跳过都没有。
        // 见面会的 Flower 不进镜头，但一键签名按它的时长描笔，同样不能是 0。
        private static readonly HashSet<MergeShotStage> TimedStages = new()
        {
            MergeShotStage.Backstage, MergeShotStage.Ignite, MergeShotStage.Intro, MergeShotStage.Solo, MergeShotStage.Duet, MergeShotStage.Live,
            MergeShotStage.Closet, MergeShotStage.Cafe, MergeShotStage.Chat, MergeShotStage.Clink, MergeShotStage.Cheers,
            MergeShotStage.Terrace, MergeShotStage.Fan, MergeShotStage.Flower,
            MergeShotStage.Shop, MergeShotStage.Reveal, MergeShotStage.Mist,
            MergeShotStage.Welcome, MergeShotStage.LightUp, MergeShotStage.Chorus
        };

        // 首演和演唱会按选项给应援棒着色，品牌日按选项试色，都逐项取 Tones、Lights 与选色音效；首演和演唱会另取 Deeps，品牌日另取 SwatchGradients。
        private static readonly MergeScheduleTemplate[] PerChoicePalette =
            { MergeScheduleTemplate.Concert, MergeScheduleTemplate.Campaign, MergeScheduleTemplate.EncoreConcert };

        [Test]
        public void StarScheduleConfigProductionPassesCrossColumnChecks()
        {
            var schedules = new TbMergeScheduleConfig(Binary("tbmergescheduleconfig")).dataList;
            var shots = new TbMergeShotConfig(Binary("tbmergeshotconfig")).dataList;
            Assert.That(schedules, Is.Not.Empty, "有明星日程");
            Assert.That(Check(schedules, shots, new TbSoundConfig(Binary("tbsoundconfig")).dataMap.Keys.ToHashSet()), Is.Empty);
            // 图和音频按地址加载，表里写错文件名要到演出时才发现。
            Assert.That(schedules.Select(row => row.BlurBackdrop).Where(name => !File.Exists(Path.Combine(Application.dataPath,
                $"BundleAssets/UIRaw/Raw/StarSchedule/{name}/{name}.png"))), Is.Empty, "虚化背景图都在");
            Assert.That(new TbSoundConfig(Binary("tbsoundconfig")).dataList.Select(row => row.Location)
                .Where(name => name.StartsWith("Star") && !File.Exists(Path.Combine(Application.dataPath, $"BundleAssets/Audios/{name}.wav"))),
                Is.Empty, "演出音频都在");
        }

        /// <summary>各模板每个阶段的必填列逐个清空，都报出表、行、主键、阶段与列，且只报这一处。</summary>
        [Test]
        public void StarScheduleConfigReportsEachEmptyShotColumn([Values] MergeScheduleTemplate template)
        {
            var (schedules, all) = Controlled();
            int id = schedules.Single(row => row.Template == template).Id;
            int checkedColumns = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].ScheduleId != id)
                    continue;
                foreach (var column in ShotColumns.Where(column => Required(template, all[i].Stage).HasFlag(column.Column)))
                {
                    var (_, shots) = Controlled();
                    column.Fill(shots[i], 0);
                    Assert.That(Check(schedules, shots), Is.EqualTo(new[]
                    {
                        $"TbMergeShotConfig 第 {i + 1} 行（Id={i + 1}） {template} 模板的 {all[i].Stage} 镜头没填 {column.Name}"
                    }));
                    checkedColumns++;
                }
            }
            Assert.That(checkedColumns, Is.Positive, $"{template} 有必填列");
        }

        /// <summary>靠时长离开的镜头逐个填 0 和负数，都报出表、行、主键与阶段，且只报这一处。</summary>
        [Test]
        public void StarScheduleConfigReportsTimedShotsWithoutDuration([Values(0, -1)] int duration)
        {
            var (schedules, all) = Controlled();
            var reported = new HashSet<MergeShotStage>();
            for (int i = 0; i < all.Count; i++)
            {
                if (!TimedStages.Contains(all[i].Stage))
                    continue;
                var (_, shots) = Controlled();
                shots[i].Duration = duration;
                var template = schedules.Single(row => row.Id == all[i].ScheduleId).Template;
                Assert.That(Check(schedules, shots), Is.EqualTo(new[]
                {
                    $"TbMergeShotConfig 第 {i + 1} 行（Id={i + 1}） {template} 模板的 {all[i].Stage} 镜头 Duration 是 {duration}，应大于 0"
                }));
                reported.Add(all[i].Stage);
            }
            Assert.That(reported, Is.EquivalentTo(TimedStages), "受控数据含全部靠时长离开的镜头");
        }

        /// <summary>每个镜头的分步文字、分步音效和后续音效各多一项、少一项，都报出表、行、主键、阶段与列，且只报这一处。</summary>
        [Test]
        public void StarScheduleConfigReportsWrongListCounts()
        {
            var (schedules, all) = Controlled();
            for (int i = 0; i < all.Count; i++)
            {
                var template = schedules.Single(row => row.Id == all[i].ScheduleId).Template;
                foreach (var (name, of) in ShotLists)
                {
                    int count = of(all[i]).Count;
                    foreach (int wrong in new[] { count - 1, count + 1 }.Where(wrong => wrong >= 0))
                    {
                        var (_, shots) = Controlled();
                        var list = of(shots[i]);
                        if (wrong < count) list.RemoveAt(wrong);
                        else list.Add(79999);
                        Assert.That(Check(schedules, shots), Is.EqualTo(new[]
                        {
                            $"TbMergeShotConfig 第 {i + 1} 行（Id={i + 1}） {template} 模板的 {all[i].Stage} 镜头 {name} 有 {wrong} 项，应为 {count} 项"
                        }));
                    }
                }
            }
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
        public void StarScheduleConfigReportsDebutAndCampaignColorsShorterThanChoices()
        {
            var (schedules, shots) = Controlled();
            schedules[0].Deeps.RemoveAt(2);
            schedules[3].SwatchGradients.Clear();
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 1 行（Id=11） Deeps 有 2 项，应与 Choices 的 3 项等长",
                "TbMergeScheduleConfig 第 4 行（Id=14） SwatchGradients 有 0 项，应与 Choices 的 3 项等长"
            }));
        }

        [Test]
        public void StarScheduleConfigReportsMissingBackdrops()
        {
            var (schedules, shots) = Controlled();
            schedules[1].BlurBackdrop = "";
            schedules[4].BackdropGradient.Middle = "";
            schedules[4].AlbumTint = "";
            schedules[5].BackdropGradient.Bottom = "ZZ";
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 2 行（Id=12） 没填 BlurBackdrop",
                "TbMergeScheduleConfig 第 5 行（Id=15） 没填 BackdropGradient.Middle",
                "TbMergeScheduleConfig 第 5 行（Id=15） 没填 AlbumTint",
                "TbMergeScheduleConfig 第 6 行（Id=16） BackdropGradient.Bottom 不是颜色：ZZ"
            }));
        }

        /// <summary>六天的大厅曲都必填：漏填或填了音效表里没有的编号，棋盘就没有音乐。</summary>
        [Test]
        public void StarScheduleConfigReportsMissingLobbyMusic()
        {
            var (schedules, shots) = Controlled();
            schedules[1].LobbyMusic = 0;
            schedules[3].LobbyMusic = 69999;
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
            {
                "TbMergeScheduleConfig 第 2 行（Id=12） 没填 LobbyMusic",
                "TbMergeScheduleConfig 第 4 行（Id=14） LobbyMusic 的音效 69999 不在 TbSoundConfig"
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
            var pixels = InkOnWhite(row, across, down);
            Color32 red = Color.red, blue = Color.blue;
            Color32 At(int x, int y) => pixels[(299 - y) * 440 + x];
            int Column(Color32 color) => Enumerable.Range(0, 300).Count(y => At(100, y).Equals(color));
            int Line(Color32 color) => Enumerable.Range(0, 440).Count(x => At(x, 200).Equals(color));
            // 笔尖盖住圆心像素和两侧各半个粗细。
            Assert.That(new[] { Column(red) + Column(blue), Column(blue) }, Is.EqualTo(new[] { (int)outerY + 1, (int)innerY + 1 }), "横笔");
            Assert.That(new[] { Line(red) + Line(blue), Line(blue) }, Is.EqualTo(new[] { (int)outerX + 1, (int)innerX + 1 }), "竖笔");
        }

        // 在 440×300 的白底上画笔迹，读回像素，首行在下。
        private static Color32[] InkOnWhite(MergeScheduleConfig row, params ScheduleInk.Stroke[] strokes)
        {
            var art = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/BundleAssets/Materials/StarPhoto.mat");
            var brush = new Material(art);
            var mesh = new Mesh();
            var image = new RenderTexture(440, 300, 0, RenderTextureFormat.ARGB32);
            var copy = new Texture2D(440, 300, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                StarSigningPrint.Paint(brush, mesh, Texture2D.whiteTexture, image, ScheduleInk.Create(strokes), row,
                    row.Template == MergeScheduleTemplate.FanMeeting);
                RenderTexture.active = image;
                copy.ReadPixels(new Rect(0, 0, 440, 300), 0, 0);
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                foreach (var made in new Object[] { brush, mesh, image, copy }) Object.DestroyImmediate(made);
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
            var pixels = InkOnWhite(row, across);
            var column = Enumerable.Range(0, 300).Select(y => pixels[y * 440 + 200]).ToArray();
            // 白底盖红、再盖蓝：绿色少掉的是外层，红色少掉的是内层。
            Assert.That(column.Sum(color => 1 - color.g / 255f), Is.EqualTo(outer).Within(.05f), "外层粗细");
            Assert.That(column.Sum(color => 1 - color.r / 255f), Is.EqualTo(inner).Within(.05f), "内层粗细");
            Assert.That(column.Any(color => color.g is > 0 and < 255), Is.True, "边缘有过渡色");
        }

        [Test]
        public void StarScheduleConfigReportsTooManyInkLayers()
        {
            var (schedules, shots) = Controlled();
            while (schedules[2].InkPrintTones.Count <= StarSigningPrint.MAX_LAYERS)
            {
                schedules[2].InkPrintTones.Add("FFFFFF");
                schedules[2].InkPrintWidths.Add(Vector2.one);
            }
            Assert.That(Check(schedules, shots), Is.EqualTo(new[]
                { "TbMergeScheduleConfig 第 3 行（Id=13） InkPrintTones 有 5 项，照片上的笔迹至多 4 层" }));
        }

        // 受控配置的大厅曲，也是受控的音效表。
        private const int LOBBY_MUSIC = 60001;

        /// <param name="sounds">音效表的编号，不填为受控配置的。</param>
        private static List<string> Check(IReadOnlyList<MergeScheduleConfig> schedules, IReadOnlyList<MergeShotConfig> shots, HashSet<int> sounds = null)
        {
            sounds ??= new HashSet<int> { LOBBY_MUSIC };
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
                Column("Deeps", row.Deeps.Count, row.Template is MergeScheduleTemplate.Concert or MergeScheduleTemplate.EncoreConcert);
                Column("SwatchGradients", row.SwatchGradients.Count, row.Template == MergeScheduleTemplate.Campaign);
                Column("Tunes", row.Tunes.Count, perChoice);
                void Text(string name, string value)
                {
                    if (string.IsNullOrEmpty(value)) errors.Add($"{at} 没填 {name}");
                }
                void Tone(string name, string value)
                {
                    if (string.IsNullOrEmpty(value)) errors.Add($"{at} 没填 {name}");
                    else if (!ColorUtility.TryParseHtmlString("#" + value, out _)) errors.Add($"{at} {name} 不是颜色：{value}");
                }
                void Gradient(string name, MergeGradient value)
                {
                    Tone(name + ".Top", value.Top);
                    Tone(name + ".Middle", value.Middle);
                    Tone(name + ".Bottom", value.Bottom);
                }
                Text("BlurBackdrop", row.BlurBackdrop);
                Gradient("BackdropGradient", row.BackdropGradient);
                Tone("AlbumTint", row.AlbumTint);
                if (row.LobbyMusic == 0) errors.Add($"{at} 没填 LobbyMusic");
                else if (!sounds.Contains(row.LobbyMusic)) errors.Add($"{at} LobbyMusic 的音效 {row.LobbyMusic} 不在 TbSoundConfig");
                for (int n = 0; n < row.SwatchGradients.Count; n++) Gradient($"SwatchGradients[{n}]", row.SwatchGradients[n]);
                void InkPair(string name, int count, string other, int others)
                {
                    if (!row.RequiresInk || count > 0 && count == others) return;
                    errors.Add($"{at} {name} 有 {count} 项、{other} 有 {others} 项，签名日至少一项且逐项对应");
                }
                InkPair("InkAreas", row.InkAreas.Count, "InkPrintAreas", row.InkPrintAreas.Count);
                InkPair("InkTones", row.InkTones.Count, "InkWidths", row.InkWidths.Count);
                InkPair("InkPrintTones", row.InkPrintTones.Count, "InkPrintWidths", row.InkPrintWidths.Count);
                if (row.InkPrintTones.Count > StarSigningPrint.MAX_LAYERS)
                    errors.Add($"{at} InkPrintTones 有 {row.InkPrintTones.Count} 项，照片上的笔迹至多 {StarSigningPrint.MAX_LAYERS} 层");

                var stages = shots.Where(shot => shot.ScheduleId == row.Id).Select(shot => shot.Stage).ToHashSet();
                if (!stages.Contains(MergeShotStage.Result))
                    errors.Add($"{at} 缺 Result 镜头（TbMergeShotConfig）");
                foreach (var stage in RequiredStages[row.Template].Where(stage => !stages.Contains(stage)))
                    errors.Add($"{at} {row.Template} 模板缺 {stage} 镜头（TbMergeShotConfig）");
            }
            var templates = schedules.ToDictionary(row => row.Id, row => row.Template);
            for (int i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                var template = templates[shot.ScheduleId];
                var required = Required(template, shot.Stage);
                foreach (var column in ShotColumns.Where(column => required.HasFlag(column.Column) && !column.Filled(shot)))
                    errors.Add($"TbMergeShotConfig 第 {i + 1} 行（Id={shot.Id}） {template} 模板的 {shot.Stage} 镜头没填 {column.Name}");
                var counts = Counts(template, shot.Stage);
                for (int n = 0; n < ShotLists.Length; n++)
                    if (ShotLists[n].Of(shot).Count is var count && count != counts[n])
                        errors.Add($"TbMergeShotConfig 第 {i + 1} 行（Id={shot.Id}） {template} 模板的 {shot.Stage} 镜头 {ShotLists[n].Name} 有 {count} 项，应为 {counts[n]} 项");
                if (TimedStages.Contains(shot.Stage) && shot.Duration <= 0)
                    errors.Add($"TbMergeShotConfig 第 {i + 1} 行（Id={shot.Id}） {template} 模板的 {shot.Stage} 镜头 Duration 是 {shot.Duration}，应大于 0");
            }
            return errors;
        }

        /// <summary>六个模板各一行：首演、品牌日与演唱会三选项，碰杯、签售与见面会单选项不配色；签售两个签名区、见面会一个；每行配齐结算镜头和模板用到的镜头，各列都填。</summary>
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
                foreach (var stage in RequiredColumns.Keys.Where(key => key.Item1 == row.Template).Select(key => key.Item2).Append(MergeShotStage.Result))
                {
                    var shot = new MergeShotConfig
                    {
                        Id = shots.Count + 1, ScheduleId = row.Id, Stage = stage, Duration = TimedStages.Contains(stage) ? 1000 : 0,
                        StepTextIds = new List<int>(), StepSounds = new List<int>(), LaterSounds = new List<int>()
                    };
                    var counts = Counts(row.Template, stage);
                    for (int n = 0; n < ShotLists.Length; n++)
                        ShotLists[n].Of(shot).AddRange(Enumerable.Range(1, counts[n]).Select(i => 78000 + shot.Id * 10 + i));
                    foreach (var column in ShotColumns.Where(column => Required(row.Template, stage).HasFlag(column.Column)))
                        column.Fill(shot, 70000 + shot.Id * 10);
                    shots.Add(shot);
                }
            return (schedules, shots);
        }

        private static MergeGradient Stops(string tone) => new() { Top = tone, Middle = tone, Bottom = tone };

        private static MergeScheduleConfig Schedule(int id, MergeScheduleTemplate template, int choices, bool palette, int inkAreas = 0)
        {
            var options = Enumerable.Range(1, choices).ToList();
            List<T> PerChoice<T>(System.Func<int, T> value) => palette ? options.Select(value).ToList() : new List<T>();
            return new MergeScheduleConfig
            {
                Id = id, Template = template, Choices = options, LobbyMusic = LOBBY_MUSIC,
                NameTextIds = options.Select(option => 90000 + option).ToList(),
                Tones = PerChoice(option => "FF000" + option), Lights = PerChoice(option => "00FF0" + option),
                Deeps = template is MergeScheduleTemplate.Concert or MergeScheduleTemplate.EncoreConcert ? PerChoice(option => "0000F" + option) : new List<string>(),
                SwatchGradients = template == MergeScheduleTemplate.Campaign ? PerChoice(option => Stops("FFFFF" + option)) : new List<MergeGradient>(),
                BlurBackdrop = "Blur" + id, BackdropGradient = Stops("10203040"), AlbumTint = "50607080",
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
