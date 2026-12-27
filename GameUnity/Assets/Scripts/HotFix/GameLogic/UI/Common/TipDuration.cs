using System;

namespace GameLogic
{
	/// <summary>
	/// 通用提示显示多久：字数 × 每字时长，夹在最短和最长之间；三个数由调用方从 TbFuncParamConfig 传入，单位毫秒。
	/// GameClientTests 编译同一份文件，所以这里不引用 Unity、Luban 生成类型或框架。
	/// </summary>
	public static class TipDuration
	{
		// 拉丁字符区的末尾：不超过它的是半角字符，中文和全角标点都在它后面。
		private const char LAST_HALF_WIDTH = '\u00FF';

		/// <summary>
		/// <paramref name="text"/> 的显示时长（毫秒）。最长小于最短时按最短显示，<paramref name="error"/> 写明两个字段，否则为空。
		/// </summary>
		public static int Of(string text, int min, int perChar, int max, out string error)
		{
			if (max < min)
			{
				error = $"TbFuncParamConfig.TipsMaxDuration {max} 小于 TbFuncParamConfig.TipsMinDuration {min}";
				return min;
			}

			error = null;
			return Math.Clamp(HalfChars(text) * perChar / 2, min, max);
		}

		/// <summary>按半个字计的字数：去掉 &lt;…&gt; 富文本标记，中文和全角标点算 2，半角字符算 1。</summary>
		private static int HalfChars(string text)
		{
			int count = 0;
			for (int i = 0; i < text.Length; i++)
			{
				int tagEnd = text[i] == '<' ? text.IndexOf('>', i) : -1;
				if (tagEnd >= 0)
					i = tagEnd;
				else
					count += text[i] <= LAST_HALF_WIDTH ? 1 : 2;
			}

			return count;
		}
	}
}
