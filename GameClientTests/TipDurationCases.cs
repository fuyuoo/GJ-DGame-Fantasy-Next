using GameLogic;

/// <summary>通用提示按字数显示多久（spec #692）：参数是受控值，不读配置表。</summary>
internal static class TipDurationCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(TipDurationFollowsTheTextLength), TipDurationFollowsTheTextLength)
    ];

    /// <summary>
    /// 两组受控参数：短句取最短、长句取最长、中间按字数；半角字符算半个，中文和全角标点算一个，富文本标记不计。
    /// 最长小于最短时写明两个字段，按最短显示。
    /// </summary>
    private static void TipDurationFollowsTheTextLength()
    {
        Expect("棋盘满", 1000, 100, 2000, 1000, "3 字不到最短");
        Expect(new string('长', 21), 1000, 100, 2000, 2000, "21 字超过最长");
        Expect("登录超时，请检查网络后重试", 1000, 100, 2000, 1300, "全角逗号算一个，共 13 字");
        Expect("登录超时，请检查网络后重试", 500, 200, 4000, 2600, "换一组参数，同一句按新的每字时长");
        Expect("Try again later.", 500, 200, 4000, 1600, "16 个半角字符（含空格和标点）算 8 字");
        Expect("还差 3 件", 100, 200, 4000, 900, "中文 3 个加半角 3 个，共 4.5 字");
        Expect("<color=#FFD166><b>还差三件</b></color>", 100, 200, 4000, 800, "标记不计，只算 4 字");
        Expect("3 < 5", 100, 200, 4000, 500, "没有配对的尖括号照常算字");

        int duration = TipDuration.Of(new string('长', 21), 1000, 100, 800, out var error);
        Check.Equal(1000, duration, "最长小于最短：按最短显示");
        Check.Equal("TbFuncParamConfig.TipsMaxDuration 800 小于 TbFuncParamConfig.TipsMinDuration 1000", error, "最长小于最短：写明两个字段");
    }

    private static void Expect(string text, int min, int perChar, int max, int expected, string what)
    {
        Check.Equal(expected, TipDuration.Of(text, min, perChar, max, out var error), what);
        Check.True(error == null, $"{what}：参数合法不报错");
    }
}
