using System;
using System.Collections.Generic;
using DGame;
using GameProto;

namespace GameLogic
{
    /// <summary>棋盘声震反馈的客户端配置入口（只导客户端的 TbBoardFeedbackConfig 与特殊落地两表），首次访问时装配。</summary>
    public class BoardFeedbackConfigMgr : Singleton<BoardFeedbackConfigMgr>
    {
        private static readonly ConfigTestOverride<BoardFeedbackSettings> s_override = new();
        private BoardFeedbackSettings m_settings;
        private bool m_assembled;

        /// <summary>装配后的配置；配置有误时首次访问报一次错，之后都为 null（棋盘照常，不出声震、不追加特殊落地）。</summary>
        public BoardFeedbackSettings Settings
        {
            get
            {
                if (s_override.Value is { } controlled)
                    return controlled;
                if (m_assembled)
                    return m_settings;
                m_assembled = true;
                try
                {
                    m_settings = BoardFeedbackSettings.Assemble(TbBoardFeedbackConfig.Instance.Data, TbBoardLandingTierConfig.DataMap,
                        TbBoardLandingFeedbackConfig.DataList, TbMergePieceConfig.GetOrDefault);
                }
                catch (Exception error)
                {
                    DLogger.Error($"棋盘反馈配置装配失败，棋盘不出声震：{error}");
                }
                return m_settings;
            }
        }

        /// <summary>受控测试换一份反馈配置（null 为正式配置），作用域释放时换回之前的。</summary>
        internal static IDisposable OverrideForTests(BoardFeedbackSettings settings) => s_override.Begin(settings);
    }

    /// <summary>
    /// 装配后的棋盘声震反馈配置。音效与文本引用、触感预设的范围、组合重复和错档由 Luban 在导表时拒绝；
    /// 特殊落地组合的发射器与掉落袋关系由 <see cref="Assemble"/> 核对，有问题时按表、行、字段一并报出，不返回部分装配的结果。
    /// </summary>
    public sealed class BoardFeedbackSettings
    {
        private const string LANDING_TABLE = nameof(TbBoardLandingFeedbackConfig);
        private readonly Dictionary<(int, int), BoardLandingTierConfig> m_landings;

        private BoardFeedbackSettings(BoardFeedbackConfig config, Dictionary<(int, int), BoardLandingTierConfig> landings)
        {
            Config = config;
            m_landings = landings;
        }

        /// <summary>开关、预设和各操作的音效与触感档位。</summary>
        public BoardFeedbackConfig Config { get; }

        /// <summary>特殊落地组合数。</summary>
        public int LandingCount => m_landings.Count;

        /// <summary>合成音效：按合成前源棋子等级取第 N 项，超出配置项数时取最后一项。</summary>
        public int MergeSound(int sourceLevel) => Config.MergeSounds[Math.Min(sourceLevel, Config.MergeSounds.Count) - 1];

        /// <summary>触感档位对应的预设，关为 null。</summary>
        public BoardHapticPreset Haptic(BoardHapticLevel level) => level switch
        {
            BoardHapticLevel.Light => Config.LightHaptic,
            BoardHapticLevel.Medium => Config.MediumHaptic,
            _ => null
        };

        /// <summary>该发射器发出的该产物是否命中特殊落地组合；命中时给出档位（含飘字文本）。</summary>
        public bool TryGetLanding(int emitterId, int pieceId, out BoardLandingTierConfig tier)
            => m_landings.TryGetValue((emitterId, pieceId), out tier);

        public static BoardFeedbackSettings Assemble(BoardFeedbackConfig config, IReadOnlyDictionary<int, BoardLandingTierConfig> tiers,
            IReadOnlyList<BoardLandingFeedbackConfig> landings, Func<int, MergePieceConfig> piece)
        {
            var problems = new List<string>();
            var map = new Dictionary<(int, int), BoardLandingTierConfig>(landings.Count);
            for (int i = 0; i < landings.Count; i++)
            {
                var row = landings[i];
                string at = $"{LANDING_TABLE} 第 {i + 1} 行（EmitterId={row.EmitterId}, PieceId={row.PieceId}）";
                var emitter = piece(row.EmitterId);
                if (emitter == null || emitter.Kind != MergePieceKind.Emitter)
                    problems.Add($"{at} EmitterId 不是发射器");
                else if (!emitter.DropBag.Exists(entry => entry.PieceId == row.PieceId))
                    problems.Add($"{at} PieceId 不在发射器 {row.EmitterId} 的掉落袋");
                if (!tiers.TryGetValue(row.Tier, out var tier))
                    problems.Add($"{at} Tier={row.Tier} 不在 {nameof(TbBoardLandingTierConfig)}");
                else if (!map.TryAdd((row.EmitterId, row.PieceId), tier))
                    problems.Add($"{at} 组合重复");
            }
            if (problems.Count > 0)
                throw new InvalidOperationException("棋盘反馈配置有误：\n" + string.Join("\n", problems));
            return new BoardFeedbackSettings(config, map);
        }
    }
}
