using System.Collections;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 信息栏的常驻提示（spec #615，票 #619）在真实棋盘页上的显示：跟着棋盘换句，选中棋子时让位，中英文都不截断。
/// 各条的条件与先后由 GameClientTests 的 BoardTip 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TIP_DEFAULT = 51000935, TIP_DEPOT_ONLY = 51000933, TIP_DELIVER = 51000930, TIP_PRODUCE = 51000931, TIP_MERGE = 51000539;
    private static readonly int[] s_plainTips = { 51000928, 51000929, 51000843, 51000844, 51000932, TIP_DEPOT_ONLY, 51000934, TIP_DEFAULT };
    private static readonly int[] s_pieceTips = { TIP_DELIVER, TIP_PRODUCE, TIP_MERGE };
    // 共用信息栏节点的其他短句，按填的内容分：不填、棋子名、两个棋子名、件数、棋子名和件数、道具名和件数。
    private static readonly int[] s_plainNotes =
    {
        51000534, 51000535, 51000536, 51000537, 51000541, 51000802, 51000804, 51000805, 51000813, 51000814, 51000820, 51000864,
        51000921, 51000922, 51000923, 51000924, 51000925
    };
    private static readonly int[] s_pieceNotes = { 51000540, 51000860, 51000863 };
    private static readonly int[] s_pairNotes = { 51000538, 51000926 };
    private static readonly int[] s_countNotes = { 51000801, 51000806, 51000812, TEXT_PARTY_NOTE, 51000861, 51000862 };
    private static readonly int[] s_pieceCountNotes = { 51000803, 51000927 };
    private static readonly int[] s_titleCountNotes = { 51000815, 51000816, 51000817 };

    /// <summary>三档屏幕、中英文：仓里有东西 → 有能合的一对 → 选中让位 → 有可交付订单；每条文案配上最长的棋子名都不截断。</summary>
    [UnityTest]
    public IEnumerator BoardTipFitsEveryScreen() => Run(GuideDayScreens("board-tip", BoardTipScreen));

    private static IEnumerator BoardTipScreen(IMergeBoardSession session, RenderTexture target)
    {
        using var scope = HandSeconds(NEVER, NEVER);
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            yield return OpenOnDay(session, HAND_DAY);
            GuideOn();
            yield return null;
            yield return null;
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                yield return null;
                string what = $"{target.name} {locale}";
                if (locale == LocalAreaType.CN)
                {
                    AssertNote(NoteOf(TIP_DEPOT_ONLY), $"{what} 仓里有东西");
                    yield return CaptureTarget(target, $"{target.name}-depot-{locale}");
                    PutGuidePiece(session, HAND_PIECE, SPARE_ID);
                    PutGuidePiece(session, HAND_OTHER, SPARE_ID);
                    yield return WaitForIdle();
                    yield return null;
                }
                AssertNote(NoteOf(TIP_MERGE, session.Rules.Pieces[SPARE_ID].MergeResultId), $"{what} 能合的一对");
                yield return CaptureTarget(target, $"{target.name}-merge-{locale}");
                yield return Tap(HAND_PIECE);
                AssertNoNote(new MergeBoardTexts().PieceDescription(SPARE_ID), $"{what} 选中棋子");
                yield return Tap(HAND_EMITTER);
                AssertNote(NoteOf(TIP_MERGE, session.Rules.Pieces[SPARE_ID].MergeResultId), $"{what} 取消选中");
                yield return AssertTipsFit(target, locale, what);
            }

            GameModule.LocalizationModule.SetLanguage(LocalAreaType.CN);
            int order = session.Rules.Days[session.State.Day - 1].OrderIds[0];
            PutOrderPieces(session, CurrentOrder(session, order));
            yield return WaitForIdle();
            yield return null;
            AssertNote(NoteOf(TIP_DELIVER, MergeOrders.Needs(session.Rules, session.State, order)[0].PieceId), $"{target.name} 可交付");
            yield return CaptureTarget(target, $"{target.name}-deliver");
            BoardGuideSaveData.Get.GuideOn = false;
            yield return null;
            yield return null;
            AssertNoNote("", $"{target.name} 关掉引导");
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    /// <summary>信息栏是一条常驻提示，不是别的短句；哪一条由 GameClientTests 的 BoardTip 用例验。</summary>
    private static void AssertTip(IMergeBoardSession session, string what)
    {
        string note = Shown("m_textGuideNote");
        AssertNote(note, what);
        Assert.That(s_plainTips.Select(id => G.R(id)).Concat(s_pieceTips.SelectMany(id => session.Rules.Pieces.Keys.Select(piece => NoteOf(id, piece)))),
            Has.Member(note), $"{what}：是常驻提示");
    }

    /// <summary>
    /// 直接把每条文案写进节点，核对没有截断，中文只有一行（策划版单行缩小）；短句没变时界面不会改写它，最后放回原来那句。
    /// 引导、道具预览与播放、发奖、派对的短句共用这个节点，一起核对。
    /// </summary>
    private static IEnumerator AssertTipsFit(RenderTexture target, LocalAreaType locale, string what)
    {
        var note = Find("m_textGuideNote").GetComponent<Text>();
        string shown = note.text;
        string longest = TbMergePieceConfig.DataList.Select(row => G.R(row.NameTextId)).OrderByDescending(name => name.Length).First();
        const int count = 63;
        var others = s_plainNotes.Select(id => G.R(id)).Concat(s_pieceNotes.Select(id => G.R(id, longest)))
            .Concat(s_pairNotes.Select(id => G.R(id, longest, longest))).Concat(s_countNotes.Select(id => G.R(id, count)))
            .Concat(s_pieceCountNotes.Select(id => G.R(id, longest, count)))
            .Concat(s_titleCountNotes.SelectMany(id => new[] { 51000813, 51000814 }.Select(title => G.R(id, G.R(title), count))));
        foreach (string tip in s_plainTips.Select(id => G.R(id)).Concat(s_pieceTips.Select(id => G.R(id, longest))).Concat(others))
        {
            note.text = tip;
            Canvas.ForceUpdateCanvases();
            Assert.That(note.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(tip.Length), $"{what}：截断：{tip}");
            if (locale == LocalAreaType.CN)
                Assert.That(note.cachedTextGenerator.lineCount, Is.EqualTo(1), $"{what}：折行：{tip}");
            if (tip == G.R(51000932))
                yield return CaptureTarget(target, $"{target.name}-full-{locale}");
        }
        note.text = shown;
    }
}
