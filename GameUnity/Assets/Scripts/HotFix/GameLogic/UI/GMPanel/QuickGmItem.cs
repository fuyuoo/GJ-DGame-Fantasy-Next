using UnityEngine.Events;
using UnityEngine.UI;

namespace GameLogic
{
	/// <summary>GM 面板快捷区的一个按钮：显示 GM 表的描述，点击执行该行。</summary>
	public partial class QuickGmItem
	{
		/// <param name="desc">按钮文字（GM 表的描述）。</param>
		/// <param name="onClick">点击时执行。</param>
		public void Init(string desc, UnityAction onClick)
		{
			m_textDesc.text = desc;
			gameObject.GetComponent<Button>().onClick.AddListener(onClick);
		}
	}
}
