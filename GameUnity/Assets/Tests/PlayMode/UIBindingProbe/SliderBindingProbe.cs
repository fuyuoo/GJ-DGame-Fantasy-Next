using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 绑定生成的最小测试控件：只读滑条、交互滑条、按钮、开关各一，生成文件 SliderBindingProbe_Gen.g.cs 由
    /// UIScriptGenerator.GenerateBindings 写出。回调只计数，计数只来自生成绑定注册的监听。
    /// </summary>
    public partial class SliderBindingProbe
    {
        public Slider ShowSlider => m_sliderProbeShow;
        public Slider DragSlider => m_sliderProbeDrag;
        public Button Button => m_btnProbe;
        public Toggle Toggle => m_toggleProbe;

        public int DragChanges { get; private set; }
        public int Clicks { get; private set; }
        public int ToggleChanges { get; private set; }

        private partial void OnSliderProbeDragChange(float value) => DragChanges++;

        private partial void OnClickProbeBtn() => Clicks++;

        private partial void OnToggleProbeChange(bool isOn) => ToggleChanges++;
    }
}
