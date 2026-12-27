# UI 进阶模式

> **适用场景**：UIWidget 创建方式、节点绑定、动效参数、列表刷新、弹窗队列、模态背景、安全区适配 | **关联文档**：[ui-lifecycle.md](ui-lifecycle.md)、[naming-rules.md](naming-rules.md)

## 内容放 Prefab

界面内容能在 Prefab 里配置的都放 Prefab：节点、布局、图片与字体引用、初始显隐、动效组件。代码只做绑定和逻辑，不在运行时用代码创建或拼装这些内容；按数据生成的内容（列表项等）用 Prefab 模板实例化，见[列表项管理](#列表项管理)。

## 动效参数

DOTween 动效的时长、延迟、位移和缩放幅度、`Ease`、`AnimationCurve` 放进该功能的 ScriptableObject，在 Play 中直接在 Inspector 调，不改代码、不重新编译。

```csharp
// GameLogic/UI/MergeBoard/MergeShopTweenSettings.cs
[CreateAssetMenu(menuName = "DGame/Tween/MergeShop")]
public sealed class MergeShopTweenSettings : ScriptableObject
{
    [SerializeField] private float m_goodsSeconds = 0.27f;
    [SerializeField] private Ease m_goodsEase = Ease.OutQuad;
    [SerializeField] private AnimationCurve m_tapScale = AnimationCurve.EaseInOut(0f, 1f, 1f, 1f);

    public float GoodsSeconds => m_goodsSeconds;
    public Ease GoodsEase => m_goodsEase;
    public AnimationCurve TapScale => m_tapScale;
}

// 界面里：资源按地址加载并持有，窗口销毁时 UnloadAsset；每次起播现读字段
goods.DOAnchorPosX(0f, m_tween.GoodsSeconds).SetEase(m_tween.GoodsEase);
```

- **现读不缓存**：不在 `OnCreate` 里把字段抄进 `const`、`static` 或局部副本，否则 Play 中改值不生效。
- **改 ScriptableObject，不改场景里的实例**：Play 中改 Prefab 实例上的组件，退出 Play 就还原；改 ScriptableObject 资源，值会保留，调完记得提交该 `.asset`。
- **分工**：调手感用 ScriptableObject；策划要改或影响玩法判定的数值进 Luban 表（如 `TbBoardAttractConfig`）；链接进 `GameClientTests` 的纯逻辑文件不能引用 Unity，时长作为带默认值的参数由界面层传入。
- **还原值**：从来源工程还原、按帧换算出的值（如 `0.23333334f`）不必主动迁，要调时再迁。
- **来源自带的 Legacy 动画**：迁入的 Legacy `Animation` 片段可以直接播，不用重做成补间；新动效仍用 DOTween。
- **热更类型**：ScriptableObject 类型定义在热更程序集 `GameLogic`，与 Prefab 上的 `UIBindComponent` 一样随资源包加载；新类型第一次接入时在热更包下验证一次能正常反序列化。

## 节点绑定

业务界面（`GameLogic/UI/` 下的窗口、Widget 及其部件）的节点引用只来自 Prefab 上的 `UIBindComponent`（序列化的组件引用列表）和生成的 `UI/Gen/<类名>_Gen.g.cs`（按序号取引用）。窗口与 Widget 类写成 `partial`，字段、`ScriptGenerator` 和按钮监听都在生成文件里：

```csharp
// UI/Gen/MergeBackpackUI_Gen.g.cs（生成，不手改）
protected override void ScriptGenerator()
{
    m_bindComponent = gameObject.GetComponent<UIBindComponent>();
    m_rectDesign = m_bindComponent.GetComponent<RectTransform>(0);
    m_scrollBagSlots = m_bindComponent.GetComponent<ScrollRect>(1);
    m_gridBagSlots = m_bindComponent.GetComponent<GridLayoutGroup>(2);
    m_itemBagSlot = m_bindComponent.GetComponent<RectTransform>(3).gameObject;
    m_textBagName = m_bindComponent.GetComponent<Text>(4);
    m_btnCloseBag = m_bindComponent.GetComponent<Button>(5);
    m_btnCloseBag.onClick.AddListener(OnClickCloseBagBtn);
}
private partial void OnClickCloseBagBtn();   // 由手写分部实现
```

- 不手写按路径、名字或子节点序号查找节点，pre-merge 红线 `ui node lookup by path` 拦截 `GameLogic/UI/` 与 `Tests/PlayMode/`；匹配的写法和逐行豁免方式见[红线规则表](../../../scripts/workflow_lib/redlines.py)。
- 生成器只绑定名字带前缀的节点（[naming-rules.md](naming-rules.md)）。要绑定的来源节点改成带前缀的名字，从来源工程迁入的 Prefab 把改名登记到 `docs/design/系统/棋盘与生产/基准/节点改名对照.md`；不绑定的节点保留来源名。
- 规则表里没有的组件（`ParticleSystem`、`PlayableDirector` 等）先绑定其节点或父节点，再按类型取：`m_goLandingRing.GetComponentsInChildren<ParticleSystem>(true)`。TMP 文字用 `m_tmp` 前缀直接绑定。
- 同一节点上的第二个组件从已绑定的字段取，不改名再绑一次：`m_btnProgressGift.GetComponent<Animation>()`。
- 不是 Widget 的部件（布局适配、表现播放等）由窗口把生成字段经构造或方法参数传入，不在部件子节点上另挂绑定组件。
- PlayMode 测试按唯一节点名查找（全局查找要求名字在场景里唯一），起名时避开其他界面已有的绑定名，例如已有多个 `m_btnClose`、`m_textTitle`，新界面用 `m_btnCloseBag` 这类带语义的名字。测试不按其全局查找的同构节点可以同名（棋盘页、背包、奖励弹窗的布局根都叫 `m_rectDesign`）。

### 生成器入口

`DGame.UIScriptGenerator`（`Assets/Editor/UIScriptGenerator/UIScriptBindingEntry.cs`）的公开静态方法，经 `script_eval` 调用，不经菜单、不写剪贴板。类名是 `DGame.UIScriptGenerator`，`UIScriptBindingEntry` 只是文件名。可直接粘贴：`var r = DGame.UIScriptGenerator.CheckAllBindings(); return r.Count == 0 ? "EMPTY" : string.Join("\n", r);`

```csharp
// 给 Prefab 内名为 nodeName 的节点（根节点用自身名字）加 UIBindComponent（已有则复用），写入类名与 UI 类型（取设置里的 uiGenTypes）。
public static void ConfigureBinding(string prefabPath, string nodeName, string className, string uiType);
// 对 Prefab 内每个属于本 Prefab 的 UIBindComponent：按节点名重建组件列表，写出 _Gen.g.cs，保存 Prefab。返回写过的 Prefab 与文件路径，空 = 没有变化。
public static IReadOnlyList<string> GenerateBindings(string prefabPath);
// 只读：返回不一致描述（Prefab、节点、差异），空 = 一致。第二个重载检查已加载的层级（测试用）。
public static IReadOnlyList<string> CheckBindings(string prefabPath);
public static IReadOnlyList<string> CheckBindings(GameObject prefabRoot);
public static IReadOnlyList<string> CheckAllBindings();   // Assets/BundleAssets 下全部带 UIBindComponent 的 Prefab

// 以下是 Inspector 按钮与剪贴板菜单的核心，公开供 EditMode 测试调用，Agent 不经 script_eval 用：
// Inspector“自动生成脚本”：只解析一次绑定源（场景实例取源 Prefab 上的组件），生成绑定；该组件 isGenImpClass 开启时再写首次实现桩。
public static IReadOnlyList<string> GenerateFromInspector(UIBindComponent bind);
// 生成绑定：Prefab Mode 里就地生成并标脏；Prefab 资源或其场景实例按资源路径生成，实例覆盖不参与。
public static IReadOnlyList<string> GenerateBindings(UIBindComponent bind);
// 写首次实现桩：实现类不存在时写，已存在返回 false；场景实例从源 Prefab 取类名、路径与回调。
public static bool GenerateImpCSharpScript(UIBindComponent bind);
// 剪贴板代码的内容（不写剪贴板）：includeListener 为 false 时只省回调声明；场景实例按源 Prefab 生成。
public static string ClipboardScript(Transform root, bool includeListener, bool isUniTask);

// 绑定计划与渲染（不写文件）：每个绑定组件只推导一次计划（条目 + 错误），三处输出都从它渲染。
public static BindingPlan PlanBinding(Transform root, string label);
public static string RenderGenFile(BindingPlan plan, BindSettings settings);   // _Gen.g.cs；BindSettings.Read(bind) 读组件设置
public static string RenderClipboard(BindingPlan plan, bool includeListener, bool isUniTask);
public static string RenderStub(BindingPlan plan, string className);
```

```text
script_eval: DGame.UIScriptGenerator.ConfigureBinding("Assets/BundleAssets/UI/MergeBoardUI.prefab", "MergeBoardUI", "MergeBoardUI", "UIWindow"); return "ok";
script_eval: DGame.UIScriptGenerator.ConfigureBinding("Assets/BundleAssets/UI/MergeBoardUI.prefab", "m_itemOrderBarCell", "MergeOrderBarCell", "UIWidget"); return "ok";   // Widget 模板，节点名须唯一
script_eval: return string.Join("\n", DGame.UIScriptGenerator.GenerateBindings("Assets/BundleAssets/UI/MergeBoardUI.prefab"));
script_recompile
script_eval: return string.Join("\n", DGame.UIScriptGenerator.CheckAllBindings());   // 空 = 一致
```

- `script_eval` 里引用绑定组件写全名 `GameLogic.UIBindComponent`，否则报 CS0246。
- **新部件按三步做**，给已有界面加节点从第二步开始：
  1. **新组件类**：写好要挂到 Prefab 上的新组件（`MonoBehaviour`），不引用生成字段，编译通过；没有新组件就跳过。
  2. **Prefab 与绑定**：搭 Prefab，调 `ConfigureBinding`、`GenerateBindings`。已有手写界面首次生成时，先删手写分部里与生成字段同名的声明，否则报 CS0102。
  3. **手写代码**：写手写分部，按生成文件增删回调实现，再 `script_recompile`（它先刷新，会导入在 Editor 外改的文件），零错误且 `CheckBindings` 为空才算完成。

  第二步之后工程暂时编译不过是正常的（回调还没实现，报 CS8795），做完第三步再编译。生成入口按类名和节点名工作，工程编译失败时仍能运行，不用为它手写 `_Gen.g.cs` 或占位文件。第二、三步放在同一次提交。
- **改 Prefab 后必须重新生成**：增删、改名、移动带前缀的节点后调 `GenerateBindings`，再 `script_recompile`。组件列表与生成文件不一致时 EditMode `UIBindingConsistencyTests` 失败并报出 Prefab 与节点。
- **控件回调**：按钮、开关总是生成监听和 `private partial` 回调；滑条只在 Prefab 里序列化的 `interactable` 开启时生成，关闭（只由代码设值，如进度条）只生成字段和取值。运行时禁用、父级 `CanvasGroup`、节点激活不参与判定。生成文件、剪贴板代码和 Inspector“生成实现类”的首次实现桩共用这条规则；场景实例按源 Prefab 判定，实例上的覆盖不算。切换滑条的 `interactable` 后重新生成，手写分部里的回调实现同步增删再 `script_recompile`（实现桩只在实现类不存在时写）。
- 出错时不写任何文件，异常信息以“生成绑定失败，未写任何文件：”开头，每行一处，含 Prefab 路径与节点层级路径：前缀命中但节点上没有对应组件、同一绑定内字段重名、同一类名的多份模板生成结果不同、缺类名或 UI 类型。写实现桩遇到缺组件、字段重名时抛同样的错误。
- 嵌套 Prefab 实例里的绑定组件跳过，由源 Prefab 自己生成；嵌套实例内要绑定的节点在外层 Prefab 里做实例改名，不改源 Prefab。
- 只支持标准变体（不生成 UniTask 版）。Inspector 上的“重新绑定组件”“自动生成脚本”和 Inspector 标题栏的“Bind”按钮走同一核心；“粘贴板代码”按钮和 `GameObject/ScriptGenerator/` 下的四个 `UIProperty*BindComponent*` 菜单只留给人工取代码。
- 旧的路径式菜单（生成 `FindChild("路径")` 的 `UIProperty*` 四个）已删除。设置项 `useBindComponent` 固定为 1：关掉后四个剪贴板菜单和标题栏“Bind”按钮不可用，也没有路径式入口可替代。

---

## 端到端 UIWindow 示例

窗口用属性覆写设置层级；节点字段、`ScriptGenerator` 和按钮 `onClick.AddListener` 由 `BagWindow_Gen.g.cs` 生成，业务写在手写的 `partial` 分部里。

```csharp
public partial class BagWindow
{
    protected override UILayer windowLayer => UILayer.UI;
    public override bool FullScreen => true;

    private readonly List<ItemWidget> m_items = new();
    private TitleWidget m_titleWidget;

    protected override void RegisterEvent()
    {
        AddUIEvent<int>(IBag_Event.OnItemChanged, _ => OnRefresh());
    }

    protected override void OnCreate()
    {
        m_titleWidget = CreateWidget<TitleWidget>(m_itemTitle);   // 生成字段，Prefab 内已有节点
        m_itemBagCell.SetActive(false);                           // 列表模板
    }

    protected override void OnRefresh()
    {
        var data = BagData.Items;
        AdjustItemNum(m_items, data.Count, m_tfContent, m_itemBagCell);
        for (int i = 0; i < data.Count; i++)
            m_items[i].SetData(data[i]);
    }

    private partial void OnClickCloseBtn() => GameModule.UIModule.CloseWindow<BagWindow>();
}
```

## UIWidget 模板

列表项、重复子块这类 Widget：模板节点命名 `m_item<名>`，父绑定只拿到它的 `GameObject`、不展开其子树；模板根用 `ConfigureBinding(prefab, "m_item<名>", "<Widget 类>", "UIWidget")` 挂自己的绑定组件，生成 `<Widget 类>_Gen.g.cs`。模板里固定份数的重复子块各自命名 `m_item<名><序号>`、各挂绑定组件、共用一个 Widget 类（同一绑定内同名字段会 CS0102）。实例用 `CreateWidgetByPrefab` 或 `AdjustItemNum` 克隆（克隆体上的绑定引用指向克隆体内部），销毁用 `UIWidget.Destroy()`，不裸 `Object.Instantiate` / `Object.Destroy`。

```csharp
// 字段与 ScriptGenerator 在 ItemWidget_Gen.g.cs（public partial class ItemWidget : UIWidget）
public partial class ItemWidget
{
    public void SetData(ItemConfig cfg)
    {
        m_textName.text = cfg.ItemName;
        m_imgIcon.SetSprite(
            cfg.IconNameMan,
            cancellationToken: gameObject.GetCancellationTokenOnDestroy());  // 传入销毁令牌，避免窗口销毁后回调继续执行
    }
}
```

---

## UIWidget 创建方式

所有泛型 `T` 必须满足 `where T : UIWidget, new()`。业务界面用 3（传生成字段）和 4–8；1、2 按路径查找节点，只留给框架，业务界面里会被红线拦截。

| # | 方法签名 | 用途 | 同步/异步 |
|---|---------|------|-----------|
| 1 | `CreateWidget<T>(string goPath, bool visible = true)` | 从当前 UI 下已有子节点路径创建（仅框架） | 同步 |
| 2 | `CreateWidget<T>(Transform parentTrans, string goPath, bool visible = true)` | 从指定父节点下的子路径创建（仅框架） | 同步 |
| 3 | `CreateWidget<T>(GameObject goRoot, bool visible = true)` | 从已存在 GameObject（生成字段 `m_item…`）创建 | 同步 |
| 4 | `CreateWidgetByPath<T>(Transform parentTrans, string assetLocation, bool visible = true)` | 同步加载资源并挂到父节点 | 同步 |
| 5 | `CreateWidgetByPathAsync<T>(Transform parentTrans, string assetLocation, bool visible = true)` | 异步加载资源并挂到父节点 | 异步 |
| 6 | `CreateWidgetByPrefab<T>(GameObject goPrefab, Transform parentTrans = null, bool visible = true)` | 从已有 prefab 克隆 | 同步 |
| 7 | `CreateWidgetByType<T>(Transform parentTrans, bool visible = true)` | 用 `typeof(T).Name` 作为资源地址 | 同步 |
| 8 | `CreateWidgetByTypeAsync<T>(Transform parentTrans, bool visible = true)` | 用 `typeof(T).Name` 异步加载 | 异步 |

示例：

```csharp
var w3 = CreateWidget<ItemWidget>(m_itemDetail);
var w4 = CreateWidgetByPath<ItemWidget>(m_tfContent, "ItemWidget");
var w5 = await CreateWidgetByPathAsync<ItemWidget>(m_tfContent, "ItemWidget");
var w6 = CreateWidgetByPrefab<ItemWidget>(m_itemCell, m_tfContent);
var w7 = CreateWidgetByType<ItemWidget>(m_tfContent);
var w8 = await CreateWidgetByTypeAsync<ItemWidget>(m_tfContent);
```

---

## Widget 创建边界坑

| 场景 | 风险 | 正确处理 |
|------|------|----------|
| `CreateWidget<T>(goRoot)` | 只包装已有节点，不会加载资源 | Prefab 内已有节点传生成字段；不用按路径的重载 |
| `CreateWidgetByPathAsync<T>` | UI 销毁后异步回调继续执行 | 内部使用 `gameObject.GetCancellationTokenOnDestroy()`；调用方仍要避免销毁后访问结果 |
| `CreateWidgetByType<T>` | 资源地址固定为 `typeof(T).Name` | 资源名和 Widget 类型名必须一致 |
| `CreateWidgetByPrefab<T>` | 克隆 prefab 后需要纳入 UIWidget 生命周期 | 用该 API，不要裸 `Instantiate` 后散落管理 |
| `AdjustItemNum` + `assetLocation` | 同步分支无 prefab 时不会使用 `assetLocation` | 需要指定地址时用异步列表 API 或手动创建 |
| `AsyncAdjustItemNum` | 返回 void，内部 `.Forget()`，不能 await | 需要等待时用 `AsyncAwaitAdjustItemNum` |
| 异步列表无 prefab 且 `assetLocation` 为空 | 会尝试异步加载空地址 | 传有效 `assetLocation` 或 prefab |
| Widget 泛型缺 `new()` | 编译失败 | `public class XxxWidget : UIWidget` 且保留无参构造 |

---

## 列表项管理

DGame 列表 API 在 `UIBase` 中：

```csharp
void AdjustItemNum<T>(List<T> itemList, int count, Transform parentTrans,
    GameObject prefab = null, string assetLocation = "")
    where T : UIWidget, new()

void AsyncAdjustItemNum<T>(List<T> itemList, int count, Transform parentTrans,
    GameObject prefab = null, string assetLocation = "",
    int maxNumPerFrame = 5, Action<T, int> updateAction = null)
    where T : UIWidget, new()

UniTask AsyncAwaitAdjustItemNum<T>(List<T> itemList, int count, Transform parentTrans,
    GameObject prefab = null, string assetLocation = "",
    int maxNumPerFrame = 5, Action<T, int> updateAction = null)
    where T : UIWidget, new()
```

普通列表：

```csharp
AdjustItemNum(m_items, data.Count, m_tfContent, m_itemPrefab);
for (int i = 0; i < data.Count; i++)
{
    m_items[i].Refresh(data[i]);
}
```

分帧刷新并等待完成：

```csharp
await AsyncAwaitAdjustItemNum(m_items, data.Count, m_tfContent, m_itemPrefab,
    maxNumPerFrame: 5,
    updateAction: (item, index) => item.Refresh(data[index]));
```

只触发异步创建，不等待：

```csharp
AsyncAdjustItemNum(m_items, data.Count, m_tfContent, m_itemPrefab,
    maxNumPerFrame: 5,
    updateAction: (item, index) => item.Refresh(data[index]));
```

SuperScrollView 代码位于 `Assets/Scripts/HotFix/GameLogic/Module/UIModule/Expansion/SuperScrollView`，大量列表优先复用它。

---

## 弹窗队列

```csharp
GameModule.UIModule.PushWindowToQueue<RewardWindow>();
GameModule.UIModule.StartPopWindowQueue();
GameModule.UIModule.ClearWindowQueue();
```

窗口关闭后 `UIModule` 会自动弹出下一个队列窗口。

---

## 模态背景

覆写 `GetModelType()` 控制背景：

```csharp
protected override ModelType GetModelType() => ModelType.NormalHaveClose;
```

可用值：

- `NormalType`
- `TransparentType`
- `NormalType75`
- `UndertintHaveClose`
- `NormalHaveClose`
- `TransparentHaveClose`
- `NoneType`

模态背景资源默认是 `ModelSprite`。遮罩只挡射线。带确认操作的弹窗还要检查三种输入，参考以下 PlayMode 用例。

- 弹窗打开前已有另一指拖动，关窗后松手不能提交旧操作（`BubbleConfirmationCancelsAnEarlierDrag`）。
- 方向键和提交键不能触发底层按钮。关闭后底层恢复操作（`BubbleConfirmationBlocksBoardNavigation`）。
- 同一窗口由不同棋盘发起时，预览和回调始终属于同一请求（`BubbleConfirmationIsIsolatedWhenGmOpensOverOnline`）。

---

## 安全区适配

```csharp
SetUIFit(m_tfRoot as RectTransform, liuHaiFit: true, bottomFit: true);
SetUINotFit(m_tfFixed as RectTransform);
```

---

## 常见错误

| 错误 | 正确做法 |
|------|---------|
| 列表增删直接 `Destroy/Instantiate` | 使用 `AdjustItemNum`、`AsyncAwaitAdjustItemNum` 或 SuperScrollView |
| 重复打开同一窗口创建多个实例 | `UIModule` 按 `WindowFullName` 复用窗口 |
| 模态背景自己复制一套 Prefab | 复用 `GetModelType()` 和 `ModelSprite` |
| 弹窗队列自己写全局队列 | 使用 `PushWindowToQueue` |
| Widget 资源放到 `Assets/Scripts` | DGame 热更 UI 在 `Assets/Scripts/HotFix/GameLogic/UI`，资源在 `Assets/BundleAssets` |
| 脚本里按路径、名字或序号找节点 | 节点改成带前缀的名字，用 `GenerateBindings` 生成字段；红线 `ui node lookup by path` 会拦截 |
| 改了 Prefab 没重新生成 | 调 `GenerateBindings` 再 `script_recompile`；`CheckAllBindings` 为空才算一致 |
| 组件内部不需要绑定的节点也用 `m_` 前缀 | 只给需要绑定的节点加 UI 前缀；同一组件被用多次时，带前缀的内部节点会生成重名字段，编译报 CS0102 |
| 窗口 prefab 嵌进其他 prefab | 窗口 prefab 单独存放、按地址加载；覆盖保存后内部 fileID 会变，嵌套覆盖会丢失 |
| 窗口根节点缺 `Canvas`、`GraphicRaycaster` | 新建或重新同步窗口后核对根节点组件，缺少时点击无响应 |
| 用脚本搭带根 `Canvas` 的 Prefab，保存后根节点锚点与缩放被清零（窗口尺寸 0、点击穿透） | 保存后用 `SerializedObject` 回写锚点与缩放，再回读核对 |
| 动效时长、`Ease`、曲线写成代码常量 | 放进功能的 ScriptableObject，起播时现读，见[动效参数](#动效参数) |
| 界面逻辑只靠 PlayMode 断言 | 拆成不引用 Unity 的源文件，链接进 `GameClientTests` 写用例；PlayMode 只验界面、Prefab、动效和端到端 |

---

## 交叉引用

| 主题 | 文档 |
|------|------|
| UIWindow 生命周期、层级、属性 | [ui-lifecycle.md](ui-lifecycle.md) |
| 事件系统（AddUIEvent / GameEvent） | [event-system.md](event-system.md) |
| 节点前缀命名规范 | [naming-rules.md](naming-rules.md) |
| 资源加载/卸载 API | [resource-api.md](resource-api.md) |
| UI 红点绑定 | [reddot-system.md](reddot-system.md) |
