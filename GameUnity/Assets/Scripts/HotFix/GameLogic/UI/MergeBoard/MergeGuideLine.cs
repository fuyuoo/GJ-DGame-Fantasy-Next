using System;
using System.Collections.Generic;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>棋盘引导高亮或手指指向的东西。</summary>
    internal enum MergeGuideTargetKind
    {
        /// <summary>棋盘格。</summary>
        Cell,
        /// <summary>整张订单卡。</summary>
        Order,
        /// <summary>订单卡的交付绿勾。</summary>
        OrderDeliver,
        /// <summary>订单卡的需求格。</summary>
        OrderNeed,
        /// <summary>临时奖励仓入口。</summary>
        Depot,
        /// <summary>背包按钮。</summary>
        Bag,
        /// <summary>进度卡。</summary>
        ProgressCard,
        /// <summary>日程入口。</summary>
        Schedule,
        /// <summary>一片棋盘格，画成一个框。</summary>
        Area,
        /// <summary>右上角的应援礼盒入口。</summary>
        AssistEntry
    }

    /// <summary>一个目标：<see cref="Id"/> 是格子下标、订单 ID 或一片格子的左上角，其余种类为 0。</summary>
    internal readonly struct MergeGuideTarget
    {
        public readonly MergeGuideTargetKind Kind;
        public readonly int Id;
        /// <summary>一片格子的右下角，其余种类为 0。</summary>
        public readonly int Last;

        public MergeGuideTarget(MergeGuideTargetKind kind, int id = 0, int last = 0)
        {
            Kind = kind;
            Id = id;
            Last = last;
        }
    }

    /// <summary>棋盘引导的“当前这句”，由 <see cref="MergeGuideWatch"/> 给出，画面部件只照着画。不引用 Unity。</summary>
    internal sealed class MergeGuideLine
    {
        /// <summary>这句的身份，以内容编号开头（如 <c>G1</c>）。同一个 Key 不重播动作、不解除收起；换了 Key 对话重新出现。</summary>
        public string Key;
        /// <summary>对话上行，已取好的本地化文本；可空。</summary>
        public string Lead;
        /// <summary>对话下行，已取好的本地化文本；为空时只显示手指。</summary>
        public string Text;
        /// <summary>阿律播欢呼，否则播讲解。</summary>
        public bool Cheer;
        /// <summary>高亮目标，0～2 个。</summary>
        public IReadOnlyList<MergeGuideTarget> Focus = Array.Empty<MergeGuideTarget>();
        /// <summary>画从 <c>Focus[0]</c> 指向 <c>Focus[1]</c> 的箭头。</summary>
        public bool Arrow;
        /// <summary>手指指向的目标，没有手指时为空。同一个 Key 期间会出现和消失，画面按最新的这句画。</summary>
        public MergeGuideTarget? Hand = null;
        /// <summary>底部信息栏的短句，已取好的本地化文本；只有手指时为空。</summary>
        public string Note;
        /// <summary>信息栏有选中的棋子或撤销提示时也换成 <see cref="Note"/>。</summary>
        public bool NoteFirst;
        /// <summary>选中着棋子时信息栏换成的说明，已取好的本地化文本；不用换时为空。</summary>
        public string SelectedNote;
        /// <summary>目标在订单栏里时，玩家滑走后停手一阵再滑回来；否则只在这句刚出现时滑一次。</summary>
        public bool KeepsInView;
        /// <summary>教玩家点开看看的订单 ID：显示着这句时整张订单卡都能点开详情，点开就算看过。别的句子为空。</summary>
        public int? OrderToOpen = null;
        /// <summary>正在教的道具棋子，不是道具教学时为 0。信息栏在 <see cref="Note"/> 旁边显示“跳过”，两种手指提示都让开。</summary>
        public int Tool;
        /// <summary>手指从这里滑到 <see cref="Hand"/>，一轮一轮重复；停在 <see cref="Hand"/> 上轻点时为空。</summary>
        public MergeGuideTarget? HandFrom;
        /// <summary>高亮之外一起垫底色的格子：示范磁铁时第一轮会合的同款，示范造型机时卷入的棋子。</summary>
        public IReadOnlyList<int> LitCells = Array.Empty<int>();
        /// <summary>示范造型机时画出的作用范围，其余为空。</summary>
        public MergeToolArea? Area;
        /// <summary>正拖着在教的道具，这句跟着落点变：拿起时照样显示对话和高亮。</summary>
        public bool Aiming;
        /// <summary>有能操作的棋子的行，对话摆在高亮上方时要让开；只有道具教学给出。</summary>
        public IReadOnlyList<int> KeepClearRows = Array.Empty<int>();
        /// <summary>对话缩小，摆在高亮左边；否则按目标摆在上方或下方。</summary>
        public bool DialogueLeft;
        /// <summary>气泡里带“▼”，提示点任意处继续。</summary>
        public bool NextMark;
        /// <summary>手指是等久了才出现的提示，指着棋子时比句子自带的小。</summary>
        public bool HandHints;

        /// <summary>同一句，加上等久了才出现的手指；身份不变。</summary>
        public MergeGuideLine WithHand(MergeGuideTarget hand)
        {
            var line = (MergeGuideLine)MemberwiseClone();
            line.Hand = hand;
            line.HandHints = true;
            return line;
        }
    }
}
