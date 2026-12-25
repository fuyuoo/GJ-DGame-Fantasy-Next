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

    /// <summary>直接把每条文案写进节点，核对没有截断；短句没变时界面不会改写它，最后放回原来那句。</summary>
    private static IEnumerator AssertTipsFit(RenderTexture target, LocalAreaType locale, string what)
    {
        var note = Find("m_textGuideNote").GetComponent<Text>();
        string shown = note.text;
        string longest = TbMergePieceConfig.DataList.Select(row => G.R(row.NameTextId)).OrderByDescending(name => name.Length).First();
        foreach (string tip in s_plainTips.Select(id => G.R(id)).Concat(s_pieceTips.Select(id => G.R(id, longest))))
        {
            note.text = tip;
            Canvas.ForceUpdateCanvases();
            Assert.That(note.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(tip.Length), $"{what}：截断：{tip}");
            if (tip == G.R(51000932))
                yield return CaptureTarget(target, $"{target.name}-full-{locale}");
        }
        note.text = shown;
    }
}
