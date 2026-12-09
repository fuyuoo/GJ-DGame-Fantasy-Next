using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 棋盘页的表现播放：<see cref="IMergeBoardView.Play"/> 与 <see cref="IMergeBoardView.CompleteAnimations"/> 的实现。
    /// 飞行、合成飞行与弹跳、遮罩收起、处置缩小、气泡破裂、订单卡完成、换天奖励弹窗；记住订单卡完成位置；等待补间；
    /// 飞行图标同步加载，<see cref="Dispose"/> 时卸载。
    /// 拥有的节点：<c>Design/tempFly</c>（飞行层）和顶栏体力、金币、钻石图标（资源的飞行落点）。
    /// 格子取自棋盘格模块，订单卡与临时奖励仓入口取自订单栏，背包按钮由窗口给出。
    /// </summary>
    internal sealed class MergeBoardPresenter : IDisposable
    {
        private const string TOP = "Design/TopBar/";
        private const float MERGE_FLY_SECONDS = 0.18f;
        private const float MERGE_POP_SECONDS = 0.2f;
        private const float UNMASK_SECONDS = 0.25f;
        private const float REWARD_FLY_SECONDS = 0.5f;
        private const float REWARD_FLY_SIZE = 110f;
        private const float SPAWN_FLY_SECONDS = 0.25f;
        private const float BUBBLE_POP_SECONDS = 0.2f;
        private const float DISPOSE_SECONDS = 0.15f;
        private const float ORDER_FLY_SECONDS = 0.35f;

        private readonly GameObject m_host;
        private readonly Transform m_tfFly;
        private readonly Dictionary<RewardType, Transform> m_flyTargets;
        private readonly Func<int, MergeBoardCell> m_cell;
        private readonly MergeOrderBar m_orderBar;
        private readonly Transform m_tfBag;
        private readonly Func<int, List<(string Icon, int Count)>> m_dayRewards;
        private readonly List<Tween> m_playing = new();
        private readonly Dictionary<string, Sprite> m_sprites = new();
        // 订单完成时订单卡的位置，按订单 ID：卡片消失后，订单奖励还要从这里飞出。跳到终态时清空。
        private readonly Dictionary<int, Vector3> m_orderOrigins = new();

        /// <param name="root">棋盘页窗口根节点；补间绑定在它上面，窗口销毁时一起回收。</param>
        /// <param name="cell">按下标取棋盘格。</param>
        /// <param name="bag">背包按钮：从背包交付的棋子从这里飞出。</param>
        /// <param name="dayRewards">某个经营日的日奖励（图标、数量），奖励弹窗展示。</param>
        public MergeBoardPresenter(Transform root, Func<int, MergeBoardCell> cell, MergeOrderBar orderBar, Transform bag,
            Func<int, List<(string Icon, int Count)>> dayRewards)
        {
            m_host = root.gameObject;
            m_tfFly = root.Find("Design/tempFly");
            m_flyTargets = new Dictionary<RewardType, Transform>
            {
                [RewardType.Stamina] = root.Find(TOP + "EnergyPart/EnergyImg"),
                [RewardType.Gold] = root.Find(TOP + "CoinPart/CoinImg"),
                [RewardType.Diamond] = root.Find(TOP + "DiamondPart/DiamondImg")
            };
            m_cell = cell;
            m_orderBar = orderBar;
            m_tfBag = bag;
            m_dayRewards = dayRewards;
        }

        /// <summary>飞行层：飞行图标和拖动中的棋子画在棋盘上面。</summary>
        public Transform FlyLayer => m_tfFly;

        /// <inheritdoc cref="IMergeBoardView.Play"/>
        public async UniTask Play(MergeEvent item, MergeCommand command, Action land, CancellationToken token)
        {
            switch (item.Kind)
            {
                case MergeEventKind.PieceDelivered:
                {
                    // 棋子离开格子（或背包按钮）飞向订单卡；格子在起飞时就空出来。
                    var from = item.Source >= 0 ? m_cell(item.Source).rectTransform.position : m_tfBag.position;
                    land();
                    var card = m_orderBar.CardOf(item.OrderId);
                    if (card != null)
                        await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, from, card, ORDER_FLY_SECONDS, token);
                    break;
                }
                case MergeEventKind.OrderDelivered:
                {
                    // 订单卡弹一下再缩小消失，落地后从栏里移走，后面的卡片补位。
                    var card = m_orderBar.CardOf(item.OrderId);
                    // 卡片不在栏里时没有完成动画，奖励也不飞：不留着以前同 ID 订单的位置。
                    m_orderOrigins.Remove(item.OrderId);
                    if (card == null)
                        break;
                    m_orderOrigins[item.OrderId] = card.position;
                    await Wait(MergeOrderBar.Complete(card));
                    break;
                }
                case MergeEventKind.DayAdvanced:
                {
                    // 奖励弹窗展示刚完成那一天的日奖励；关闭后才落地换天。取消时由 CompleteAnimations 关掉弹窗。
                    var closed = new UniTaskCompletionSource();
                    GameModule.UIModule.ShowWindow<MergeRewardPopupUI>(new MergeRewardPopupData
                    {
                        Day = item.FinishedDay, Rewards = m_dayRewards(item.FinishedDay), Closed = () => closed.TrySetResult()
                    });
                    using (token.Register(() => closed.TrySetResult()))
                        await closed.Task;
                    break;
                }
                case MergeEventKind.ResourceChanged when item.Amount > 0 && item.Source < 0 &&
                                                         RewardOrigin(command) is Vector3 origin:
                    await Fly(MergeIcons.Resource(item.ResourceType).Icon, origin, m_flyTargets[item.ResourceType],
                        REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.RewardStored when item.Source < 0 && RewardOrigin(command) is Vector3 origin:
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, origin, m_orderBar.Depot,
                        REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.PiecesMerged:
                {
                    // 源格棋子飞到目标格，落地后目标格弹一下。
                    var moving = m_cell(item.Source).Item;
                    DOTween.Kill(moving);
                    await Wait(moving.DOMove(m_cell(item.Target).rectTransform.position, MERGE_FLY_SECONDS)
                        .SetEase(Ease.InQuad));
                    moving.localPosition = Vector3.zero;
                    if (token.IsCancellationRequested)
                        return;
                    land();
                    var merged = m_cell(item.Target).Item;
                    DOTween.Kill(merged);
                    await Wait(merged.DOPunchScale(Vector3.one * 0.25f, MERGE_POP_SECONDS, 1, 0f));
                    merged.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.CellStateChanged when m_cell(item.Target).Mask.gameObject.activeSelf:
                {
                    // 遮罩揭开：桌布收起后才露出半遮罩棋子。
                    var mask = m_cell(item.Target).Mask;
                    DOTween.Kill(mask);
                    await Wait(mask.DOScale(0f, UNMASK_SECONDS).SetEase(Ease.InBack));
                    if (!token.IsCancellationRequested)
                        land();
                    mask.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.ResourceChanged when item.Amount > 0 && item.Source >= 0:
                    await Fly(MergeIcons.Resource(item.ResourceType).Icon, m_cell(item.Source).rectTransform.position,
                        m_flyTargets[item.ResourceType], REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.RewardStored when item.Source >= 0:
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, m_cell(item.Source).rectTransform.position,
                        m_orderBar.Depot, REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.PieceSpawned when item.Source >= 0:
                    // 发射器产出、合成后掉落：棋子从来源格飞到落点。GM 生成的没有来源格，直接出现。
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, m_cell(item.Source).rectTransform.position,
                        m_cell(item.Target).rectTransform, SPAWN_FLY_SECONDS, token);
                    break;
                case MergeEventKind.RewardClaimed:
                    await Fly(TbMergePieceConfig.DataMap[item.Piece].Icon, m_orderBar.Depot.position,
                        m_cell(item.Target).rectTransform, REWARD_FLY_SECONDS, token);
                    break;
                case MergeEventKind.PieceDisposed:
                {
                    // 出售、删除：棋子缩小消失；出售的金币随后从这一格飞到顶栏，落地入账。
                    var disposed = m_cell(item.Source).Item;
                    DOTween.Kill(disposed);
                    await Wait(disposed.DOScale(0f, DISPOSE_SECONDS).SetEase(Ease.InBack));
                    if (!token.IsCancellationRequested)
                        land();
                    disposed.localScale = Vector3.one;
                    break;
                }
                case MergeEventKind.BubbleReleased:
                case MergeEventKind.BubbleEnded:
                {
                    // 气泡破掉后才露出里面的棋子（释放）或替换棋子（戳破）。
                    var bubble = m_cell(item.Target).Bubble;
                    DOTween.Kill(bubble);
                    await Wait(bubble.DOScale(1.3f, BUBBLE_POP_SECONDS).SetEase(Ease.OutQuad));
                    if (!token.IsCancellationRequested)
                        land();
                    bubble.localScale = Vector3.one;
                    break;
                }
            }
        }

        /// <summary>没有来源格的奖励从哪里飞出：订单奖励从完成的订单卡，日奖励从奖励弹窗所在的屏幕中央；其他指令没有。</summary>
        private Vector3? RewardOrigin(MergeCommand command) => command.Kind switch
        {
            MergeCommandType.DeliverOrder when m_orderOrigins.TryGetValue(command.A, out var card) => card,
            MergeCommandType.ClaimDayReward => m_tfFly.position,
            _ => null
        };

        /// <summary>
        /// 图标从一处飞到另一处：奖励飞向顶栏或临时奖励仓入口，产出和领取的棋子飞向落点格，交付的棋子飞向订单卡。
        /// 取消后停止飞行；飞行对象无论播完、取消还是出错都会销毁。
        /// </summary>
        private async UniTask Fly(string icon, Vector3 from, Transform target, float seconds, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return;

            var flying = new GameObject("MergeRewardFly", typeof(RectTransform), typeof(Image));
            try
            {
                var rect = (RectTransform)flying.transform;
                rect.SetParent(m_tfFly, false);
                rect.sizeDelta = Vector2.one * REWARD_FLY_SIZE;
                rect.position = from;
                var image = flying.GetComponent<Image>();
                image.sprite = Icon(icon);
                image.raycastTarget = false;
                var tween = rect.DOMove(target.position, seconds).SetEase(Ease.InOutQuad);
                using (token.Register(() => tween.Kill()))
                    await Wait(tween);
            }
            finally
            {
                UnityEngine.Object.Destroy(flying);
            }
        }

        /// <summary>等补间结束或被杀掉。跳到终态时由 <see cref="CompleteAnimations"/> 直接完成。</summary>
        private UniTask Wait(Tween tween)
        {
            var finished = new UniTaskCompletionSource();
            m_playing.Add(tween);
            tween.SetLink(m_host).OnKill(() =>
            {
                m_playing.Remove(tween);
                finished.TrySetResult();
            });
            return finished.Task;
        }

        /// <inheritdoc cref="IMergeBoardView.CompleteAnimations"/>
        public void CompleteAnimations()
        {
            foreach (var tween in m_playing.ToArray())
                tween.Kill(complete: true);
            m_orderBar.CompleteAnimations();
            m_orderOrigins.Clear();
            // 没播完的换天表现被丢掉：奖励弹窗不再留着。
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
        }

        /// <summary>飞行图标同步加载并缓存。</summary>
        private Sprite Icon(string location)
        {
            if (!m_sprites.TryGetValue(location, out var sprite))
                m_sprites[location] = sprite = GameModule.ResourceModule.LoadAsset<Sprite>(location);
            return sprite;
        }

        /// <summary>卸载飞行图标。</summary>
        public void Dispose()
        {
            foreach (var sprite in m_sprites.Values)
                GameModule.ResourceModule.UnloadAsset(sprite);
            m_sprites.Clear();
        }
    }
}
