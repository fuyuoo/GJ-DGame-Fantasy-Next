using System;
using System.Threading;
using DGame.SharedGameplay;

namespace GameLogic
{
    internal interface IMergeBoardView
    {
        void Render(MergeBoardViewData data);

        /// <summary>逐逻辑秒的定时更新：只改体力倒计时、充能遮罩和跳过价格，其余显示不动。</summary>
        void ShowTimers(MergeBoardViewData data);

        /// <summary>
        /// 开始播放一条事件的表现，立即返回。到达落地时刻时调用 <paramref name="land"/>（界面此时才显示这条事件的结果），
        /// 之后可以继续播收尾动画；播完调用 <paramref name="complete"/>，参数为是否出错。两个回调都可以在本方法返回前同步调用。
        /// 取消后尽快结束，回调调不调都会被忽略。
        /// 产物出现（<see cref="MergeEventKind.PieceSpawned"/>）和发射器耗尽换棋（<see cref="MergeEventKind.EmitterDepleted"/>）落地就是播完：
        /// 排在最后时落地即解锁格子，<paramref name="land"/> 之后要在同一次调用里 <paramref name="complete"/>，不能再等收尾动画。
        /// 换天（<see cref="MergeEventKind.DayAdvanced"/>，奖励弹窗）的 <paramref name="land"/> 是“放行”：玩家点下领取时调用，
        /// 队列在这次调用里起播这条指令的其余全部事件（日奖励收益、经营日遮罩）；没放行就 <paramref name="complete"/> 视为放行加播完。
        /// 换天的显示变化不随它落地：换天与其余事件全部播完后队列再请求 <see cref="PlayNewDay"/>，回报完成才生效。
        /// </summary>
        /// <param name="command">产生这条事件的指令：订单奖励从订单卡飞出，日奖励从奖励弹窗飞出。</param>
        void Play(MergeEvent item, MergeCommand command, Action land, Action<bool> complete, CancellationToken token);

        /// <summary>
        /// 这条已提交指令的整段表现，没有时为 null，按事件顺序逐条 <see cref="Play"/>。
        /// 领取日奖励不问：换天有自己的放行、模态和新一天弹窗。
        /// </summary>
        IMergeStage StageOf(MergeCommitted commit);

        /// <summary>
        /// 成功操作的反馈时点：表现队列在把发射器产物（起飞）或合成结果（回弹）交给 <see cref="Play"/> 之前调用，每条事件最多一次；
        /// 发射器产物在 <c>land</c> 里落地之后再调用一次（<see cref="MergeFeedbackKind.Land"/>，落点已显示产物）。
        /// 界面按客户端配置播音效、请求触感、追加特殊落地表现，声音、设备或特效出错自己兜住、不抛出（调用发生在会话提交或落地的回调里）。
        /// </summary>
        void Feedback(MergeFeedback feedback);

        /// <summary>
        /// 一条不随表现时点的声音意图：拒绝（充能中、满盘、满包）、前台自然恢复、跳过充能（见 <see cref="MergeSoundCause"/>），当下给出、不震。
        /// 界面按客户端配置换成音效，出错自己兜住、不抛出。
        /// </summary>
        /// <param name="operation">跳过充能为本页被接受的操作序号；拒绝与自然恢复不是被接受的操作，为 0。</param>
        void Cue(MergeSoundCause cause, long operation);

        /// <summary>
        /// 播放新一天弹窗（日历从 <paramref name="oldDay"/> 翻到 <paramref name="newDay"/>），立即返回。领日奖励的其余表现全部播完、
        /// 奖励弹窗已关后由队列请求；自然结束、跳过、打开失败或播放出错都调用一次 <paramref name="complete"/>（可以在本方法返回前同步调用），
        /// 换天的显示变化（经营日、新一天订单入场、解除整盘模态）这时才生效。取消（跳到终态）后关窗、不再回报（迟到的回报也会被忽略）。
        /// </summary>
        void PlayNewDay(int oldDay, int newDay, Action complete, CancellationToken token);

        /// <summary>
        /// 最后一个配置日的领取表现全部播完、棋盘已经可以操作后请求一次：<paramref name="finishedDay"/> 有明星日程时打开收齐的相册。
        /// 表现被打断（切后台、快照恢复、关页）或出错时不请求。
        /// </summary>
        void ShowFinale(int finishedDay);

        /// <summary>把正在播放的补间直接完成。</summary>
        void CompleteAnimations();

        /// <summary>指令被拒绝时给玩家的一句提示。</summary>
        void ShowTip(string text);

        /// <summary>阿律的对话正显示着，没有被点掉。</summary>
        bool DialogueShown { get; }

        /// <summary>玩家点击发射器因体力不足被拒：打开体力不足弹窗（显示参数在 <see cref="MergeBoardViewData"/> 的体力商品字段）。</summary>
        void OpenStaminaPopup();

        /// <summary>详情页点“前往商城”：详情页已随这次整体重算关闭，打开商城。</summary>
        void OpenShop();

        /// <summary>点进行中或已完结的进度卡、或点头像星标，打开进度弹窗（显示参数在 <see cref="MergeBoardViewData.ProgressPopup"/>）。</summary>
        void OpenProgressPopup();

        /// <summary>打开应援弹窗，内容取 <see cref="MergeBoardViewLogic.AssistPopup"/>。</summary>
        void OpenAssistPopup();
        void OpenSchedule();

        /// <summary>
        /// 合成吸引：播放 <paramref name="first"/> 与 <paramref name="second"/>（格子下标，first 小于 second）这一对，立即返回；
        /// 上一对还在播时先停掉它。同一对再次到来（检查间隔到点）从头重播。
        /// </summary>
        void PlayAttract(int first, int second);

        /// <summary>停止合成吸引：<paramref name="immediate"/> 为假时棋子按补间复位，为真时直接到终态。没有在播时无效。</summary>
        void StopAttract(bool immediate);
    }

    /// <summary>棋盘页文本来源：界面逻辑只经它取文本，不直接读文本模块和棋子表。</summary>
    internal interface IMergeBoardTexts
    {
        /// <summary>按文本 ID 取文本，<paramref name="args"/> 填进文本里的占位。</summary>
        string Text(int id, params object[] args);

        string PieceName(int pieceId);

        string PieceDescription(int pieceId);
    }
}
