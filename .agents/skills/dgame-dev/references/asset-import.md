# 来源素材迁入与导入

> **适用场景**：从来源工程迁入图标、界面图集、字体、Spine、特效；图片导入设置与图集 | **关联文档**：[resource-api.md](resource-api.md)、[naming-rules.md](naming-rules.md)、[unity-cli](../../unity-cli/SKILL.md)

来源工程素材位于 `D:\Games\Client\GameClient\Assets\GameResource`，归用户所有，按功能分批迁入；规则见 `GameUnity/AGENTS.md`「界面素材与动效」。所有导入、图集和 meta 由 Unity 资源数据库命令生成，不手写、不照搬来源 `.meta`；别的开发线已迁入同一文件时复用它的 `.meta`（[导入步骤](#导入步骤)第 0 步）。

## 放哪里

YooAsset 收集配置在 `GameUnity/Assets/Editor/AssetBundleCollector/AssetBundleCollectorSetting.asset`，各组都用 `AddressByFileName`：**资源地址就是文件名，全工程必须唯一**，否则后加载的同名资源会顶替前者。

| 素材 | 目录 | 说明 |
|---|---|---|
| 打进图集的界面切图、棋子图标 | `Assets/BundleAssets/UIRaw/Atlas/<分组>/` | 图集工具按目录生成图集到 `Assets/AssetArt/Atlas`；`Background` 子目录单独成图 |
| 不进图集的大图、单张图 | `Assets/BundleAssets/UIRaw/Raw/<分组>/` | 图集工具排除此目录；**不要把单独加载的切图放进 `UIRaw/Atlas`**，图集工具会按图集规则处理它 |
| 窗口 prefab | `Assets/BundleAssets/UI/` | 窗口 prefab 不嵌进其他 prefab，DGame 按地址单独加载 |
| 字体 | `Assets/BundleAssets/Fonts/` | `HanChanYunMoHei-Bold.ttf` 是裁过字的，不手工替换；完整字体在 `Tools/FontSubset/Source/`，见[界面字体裁字](#界面字体裁字) |
| 音效 | `Assets/BundleAssets/Audios/` | 经音效配置表按地址加载（`SoundConfigMgr`），不靠 GUID 引用；文件名沿用来源。压缩与流式见[音频导入](#音频导入) |
| 视频 | `Assets/BundleAssets/Videos/` | 地址是文件名，由配置表指定（开场视频见 `TbFuncParamConfig.OpeningVideoAddress`）；`link.xml` 已保留 `UnityEngine.VideoModule` |
| 特效、Spine | `Assets/BundleAssets/Effects/` 或对应功能目录 | 先核对收集分组再放 |
| 特效依赖的材质、贴图、着色器、序列帧图、Timeline 与 Legacy 动画 | `Assets/AssetArt/Effects/`（`Materials`、`Textures`、`Shaders`、`Timelines`、`Animations`） | 不在收集范围，只随特效 Prefab 作依赖打包、不占地址；`01.mat`、`fx_energy` 这类泛名或与界面图同名的资源放这里不撞地址 |
| TMP 字体资产、精灵资产与材质预设 | `Assets/AssetArt/TMP/` | 只随界面 Prefab 作依赖打包、不占地址：精灵图是 Multiple，不符合 UIRaw 约定；字体资产与 `BundleAssets/Fonts` 里的 ttf 同名，放进去会撞地址。迁入后字体资产的字体源改指本工程 ttf，精灵资产挂在文字组件上，不改 `TMP Settings` |

文件名沿用来源工程命名；与本工程已有资源重名时加功能前缀，并在任务记录里写明映射。

### 界面字体裁字

工程里的 `HanChanYunMoHei-Bold.ttf` 只留 GB2312、常用符号和工程里实际出现的字（导表结果、`BundleAssets/UI` 的 Prefab 文字、热更代码和共享玩法的字符串，不含 `Editor` 目录和 Fantasy 上游副本），清单在 `Tools/FontSubset/charset.txt`。别的字在手机上改用系统字体，粗细和字宽都会变。

改文案、导表或改 Prefab 文字后跑一次检查，不开 Unity，几秒：

```bash
dotnet run --project GameClientTests -- --filter FontCoversEveryShownCharacter
```

失败时会列出缺的字和所在文件。确实要用这个字就重新裁一次（先按 `Tools/FontSubset/requirements.txt` 装好 `fonttools`），写错的字直接改文案：

```bash
python -X utf8 Tools/FontSubset/subset.py build
```

`build` 会列出工程里用到、源字体也没有的字和所在文件，标“新出现”的是这次才有的：它们在手机上用系统字体显示，之后检查不再报，不想这样就换字。

然后在本线 Editor 刷新资源，再跑一次检查，把字体和 `charset.txt` 与文案一起提交。`.meta` 不动，Prefab 引用不变。换整份字体时替换 `Source/` 里的文件再 `build`；裁后的内部名是 `DGame UI Sans`，因为协议不许改过的字体沿用原名。在 Editor 里对比新旧字体时每轮只导入一次：每次重新导入约 18 MB 不释放，反复导入会吃光内存，只能重开 Editor。

### 音频导入

- 全部音频统一 Vorbis、质量 70%，不加安卓单独设置（图片可以加，音频加了检查会报）。新文件第一次导入时由 `AudioImportDefaults`（`Assets/DGame/Editor/Utility/`）自动设好，已有 `.meta` 的不动；要改质量只改那里的常量，再用导入接口批量改现有音频。
- 7 秒及以上用流式加载（Load Type 为 Streaming），只走音乐声道，不当音效叠播；不到 7 秒的不用流式。这一项不会自动设：导入后用 `asset set_import_settings` 改，漏了由下面的[检查](#检查)报出。
- 新增循环播放的流式音乐后，跑 PlayMode 用例 `StreamingMusicLoopsWithoutGap` 核对接缝；它只读 16 位 PCM 的 wav。

### 特效迁入

- 先用 `python -X utf8 .agents/scripts/unity_yaml.py` 只读来源 YAML，不另写临时脚本：`tree <prefab> [--filter 子串]` 列节点路径、激活、组件（脚本名）、矩形和嵌套实例来源；`timeline <prefab> <playable> [--filter 子串]` 列 Director 的 Timeline GUID 是否一致、轨道绑定、片段区间、曲线是否解析、Control 目标，末尾汇总全部轨道的空绑定与未解析曲线。GUID 默认在 Prefab 所在工程查，`--project` 可改。
- 资源导入命令只复制文件，迁入后 GUID 是新的：先迁贴图、着色器，再迁材质并用 `material set_properties` 重新挂贴图，再迁 Prefab 并用 `component set_properties` 重新挂粒子渲染器的材质，`AssetDatabase.SaveAssets()` 落盘后读回引用。材质里着色器用不到的旧属性仍指向来源 GUID，无害，不必清理。
- `unity_yaml.py` 只解析脚本 GUID 与节点，资产依赖仍用来源 Prefab 里的 `guid:` 反查来源 `.meta`（特效依赖常分散在 `GameResource/Effect` 与 `vfx_folder`）。复制保留文件内 fileID：Prefab 里的组件可直接用 `GlobalObjectId_V1-1-<新 Prefab guid>-<来源 fileID>-0` 作 target，fileID 取自来源 YAML 的 `--- !u!<类型> &<id>`。
- 来源是嵌套 Prefab 的变体（如 `BoardItemEmitterLandingRingEffect` 套 `fx_normalchess_ring_001`）：先迁基础 Prefab，在临时场景里实例化、照来源变体改覆盖项，再用 `prefab create` 存成变体；临时场景用完删除。把特效嵌进已有界面 Prefab 也用临时场景：实例化两者，`gameobject_set_parent`（`world-position-stays=false`）后 `prefab_apply_overrides`，切回 `GameStart` 再删临时场景。
- 本工程是内置管线，来源材质用 URP Shader Graph（`ParticleBasic[maintex]` / `[mask]`，都是 Alpha 混合）时不装 URP，按 alpha 来源改绑一并迁入的来源 CG 着色器（放 `AssetArt/Effects/Shaders`），再与来源截图比对：

  | 来源 alpha | 改绑 | 属性对应 |
  |---|---|---|
  | 遮罩 `_ChannelMask_Texture` 的 R 通道（`[mask]` 固定取 R；没挂 `_MainTexCustom` 时 `_AlphaFrom_A_or_R` 不起作用） | `CGJOY/Effect/blend_mask`（`Effect_blend_mask.shader`） | 遮罩挂 `_MaskTex`，主贴图挂 `_MainTex`（没有留空即白）；HDR 的 `_MainColor` 拆成 `_Color` = `_MainColor` ÷ 最大分量、`_ColorLight` = 最大分量（上限 8），`_Alpha` 填 `_Color.a` |
  | 主贴图 A 通道 | `EffectPreview/Particles/AlphaBlend` | 主贴图挂 `_MainTex` |
  | 本来就是叠加 | `EffectPreview/Particles/Additive` | 同来源 |
  | `[maintex]` 材质覆盖成叠加（`_Blend` 2、`_SrcBlend` 5、`_DstBlend` 1；Shader Graph 开了 Allow Material Override） | `EffectPreview/Particles/Additive` | `_MainTexCustom` 挂 `_MainTex`，`_MainColor` 填 `_Color`（`_Alpha` 乘进 alpha）；来源与它同样乘顶点色（奖励弹窗烟花 10 个材质） |

  `blend_mask` 把 RGB 也乘了 `mask.r` 再按 `SrcAlpha` 混合，半透明边缘比来源暗：`_ColorLight` ≥ 4 的亮光被饱和掩盖（资源满级光效接近来源）；`_MainColor` 为 1 的白色柔光会画成比底色暗的灰圈（落地光环 `fx_touch_003` 实测），这类改用 `Additive`（略亮）。遮罩在 R 通道、alpha 全不透明的贴图不能用 `AlphaBlend`（会画出不透明黑方块）。来源用内置粒子着色器的材质直接可用。
- 来源是 URP 工程时，材质文件里带一个 `AssetVersion` 子对象（`--- !u!114` 的 `MonoBehaviour`，`m_Script` guid `d0353a89b1f911e48b9e16bdc9f2e058`，只有 `version` 一个字段）。本工程没有 URP，它是脚本丢失的子对象，打 AB 时每个报一条 `Script attached to '' in scene … is missing`。它加载出来是 null，资源数据库接口删不掉（2022.3 没有 `RemoveScriptableObjectsWithMissingScript`），迁入后直接从 `.mat` 文本里删掉这一整段，刷新后用 `LoadAllAssetsAtPath` 确认只剩材质本体。查残留：`rg -l d0353a89b1f911e48b9e16bdc9f2e058 GameUnity/Assets`。
- 来源引用的材质在来源工程里本来就不存在（`.meta` 查不到 GUID）时迁入后置空；置空的渲染器只要仍会发射粒子、在内置管线下画出错误色，就关闭它（以来源运行截图为准）。发射关闭的粒子系统置空即可。
- 变体与嵌套实例的覆盖项（`looping`、渲染器 `m_Enabled`、`m_IsActive` 等）读来源 YAML 的 `m_Modifications` 逐条照迁，不只看基础 Prefab。
- 来源 Prefab 带自定义脚本（`GameImage`、`GameText`、`BaseUI` 等）时，迁入副本里它们是缺失脚本，直接改 Prefab 资源对象后 `SaveAssets` / `SavePrefabAsset` 都不会落盘。改在 `PrefabUtility.LoadPrefabContents` 里做：粒子材质按来源子节点序号路径重挂（同名兄弟节点不歧义），`RemoveMonoBehavioursWithMissingScript` 后按来源字段加 `Image`，文字从本工程原界面 `ComponentUtility.CopyComponent` 过来，再 `SaveAsPrefabAsset` 到目标路径（覆盖保存 GUID 不变）。迁入副本放临时目录，用完删除。
- Timeline 迁入：`.playable` 与 Legacy `.anim` 直接复制；Director 的 `m_PlayableAsset` 与 `m_SceneBindings` 键（轨道在 Timeline 文件内的 fileID 不变）在上一步里用 `SerializedObject` 按来源顺序重填，Control 轨道的 `m_ExposedReferences` 是 Prefab 内引用，原样保留。曲线绑定用 `AnimationUtility` 改：`GetCurveBindings` 里来源自定义脚本的类型是 `MonoBehaviour`，按属性名换成等价组件（`m_Color.a` → `Image`，`m_fontColor.a` → `Text.m_Color.a`；节点换成 TMP 时保留 `m_fontColor.a`，组件换 `TextMeshProUGUI`），代码要绑定的节点改名时同步改路径；`SetEditorCurve(旧, null)` 再 `SetEditorCurve(新, 曲线)`。读回时对来源与本工程各跑一次 `unity_yaml.py timeline`，比较末尾汇总的空绑定与未解析曲线。
- 序列帧迁入：帧图放 `AssetArt/Effects/Textures/`，导入设置照来源（Sprite / Multiple，切片 rect 与 internalID 照来源 `.meta`）；来源 `SpriteRenderer` 节点改成 UGUI `Image`（不接射线）加 `GameLogic.SpriteAnim`，帧序与 `fps` 照来源 Prefab 的 `SpriteAnim` 序列化值，`sizeDelta` 按来源画面大小换算（如格子遮罩翻开 `tablecloth_01`，16 帧、25 fps）。`SpriteAnim` 在 Prefab 上默认不启用，由代码 `PlayOnce` / `Stop`。
- 贴图按来源同一资源调整导入设置（特效贴图多为 Default 类型、开 Mipmap、Clamp 或 Repeat、`npotScale` 照来源）。
- Spine 多页图集用 `SkeletonGraphic` 绘制时，`TexturesMultipleCanvasRenderers` 只增不减：核对本帧画了哪些页，贴图列表截到 `MaterialsMultipleCanvasRenderers.Length`，后面是旧页。
- 特效挂在 UIParticle 下时，`ParticleSystem.isPlaying` 恒为 false；测试判断“在播放”用 `OfflineMergeBoardTests.ParticlesPlaying`（看有没有活粒子），启用当帧为 0，等一帧再断言。显隐切整个特效实例。编辑模式下取图时，刚激活的 UIParticle 第一次 `Camera.Render` 画不出来，先空渲染一遍再取（#383）。
- 界面层的缩放只缩 X、Y，Z 一直是 1。挂在 UIParticle 下的粒子若节点绕 X 轴转了 ±90°、缩放模式又是 `Hierarchy`，画面的高会取没缩过的 Z，图案被压窄；`Hierarchy` 还会把父级缩放乘两次。这类粒子把缩放模式设成 `Local`，并放大渲染器的 `Max Particle Size`（默认值会截断尺寸），再在屏幕上量宽高比，不靠调节点缩放去凑。
- UIParticle 下用代码手动 `Emit` 时，粒子系统会多走一帧，核对时刻要算上；大粒子画出来偏小，先查渲染器的 `Max Particle Size`。

### 角色骨骼

订单角色和引导的阿律用 Spine 二进制：源 JSON 在 `Tools/SpineSkeleton/Source/<Guide|OrderRole>/`，二进制 `<名字>.skel.bytes` 和 `_SkeletonData` 在 `BundleAssets/Actor/Spine/` 的同名子目录，图集和贴图在 `AssetArt/Spine/`。JSON 不能放进 `Assets`：Spine 编辑器插件会再导入一份，还会打进包里。

- 改动作：
  1. 用新 JSON 覆盖 `Source` 里的同名文件，跑 `dotnet run --project Tools/SpineSkeleton -- convert <名字>`。它写之前逐值比对，遇到不支持的字段报出名字、不写文件。
  2. Editor 里对这份 `.skel.bytes` 单独 `AssetDatabase.ImportAsset`。
  3. JSON 和 `.skel.bytes` 一起提交。
- 加新角色：
  1. JSON 放进 `Source/OrderRole/`，先 `convert <名字> --out <临时目录>`，确认能转。
  2. 关掉本线 Editor，把贴图、图集（`.atlas.txt`）和 `.skel.bytes` 都放到位，再打开。**图集和骨骼必须在同一批导入**，Spine 插件才会自动建好 `_SkeletonData`。
  3. 分两批导入时插件找不到图集，会弹模态对话框卡住 Editor：取消，选中图集和 `.skel.bytes` 一起 Reimport。
- 不改名、不换 `.skel.bytes` 的 GUID，`_SkeletonData` 靠它引用骨骼。文件名里的 `.skel` 也不能少，Spine 靠它选二进制读取。
- 核对：`dotnet run --project GameClientTests -- --filter SpineSkeleton`，源 JSON 和二进制对不上、多出或缺少文件、资源目录里有骨骼 JSON 时失败，并写明角色和该跑的命令。

### TMP 迁入

- 精灵资产：png 按来源 rect 用 `set_import_settings` 的 `spritesheet` 切成 Multiple；来源切片的 `internalID` 可能为 0，导入后是新 ID，`m_SpriteGlyphTable[i].sprite` 按 rect 对到新 `.meta` 的 internalID，`spriteSheet` 与材质 `_MainTex` 改指新 png。
- 字体资产：`m_SourceFontFileGUID` 是字符串，`component_set_field` 的 value 直接写 GUID、不加引号；`m_SourceFontFile` 与 `m_SourceFontFile_EditorRef` 用 `{"path": …}`。迁入后用 `script_eval` 确认要显示的字符（含界面文本表各语言列）都在 `characterLookupTable` 里，都在就把 `atlasPopulationMode` 设为 `Static`；保持 `Dynamic` 时缺字会在 Play 中生成新字形并改写入库的资产。
- 来源自定义描边（`GameText` + `TMP_SDF_PSD2UGUI_FX`）不迁，新建 TMP Outline 材质预设按截图调参。新建的 TMP 材质首次进 Play 会重算 `_ScaleRatio*` 并改写文件：提交前跑一次相关 PlayMode，把改写一并提交，跑后 `git status` 应干净。
- `Text` 换 TMP 时在临时场景删 `Text`、`Shadow`/`Outline`、`UITextIDBinder`（未定义 TextMeshPro 宏时只认 `Text`），加 `TextMeshProUGUI` 并设字体资产、材质与精灵资产；测试 asmdef 加 `Unity.TextMeshPro`。精灵名取资源表图标名，不写死。

## 导入步骤

0. 迁入前查别处是否已有：`git ls-tree -r --name-only origin/main` 与 `git worktree list` 里各开发线的分支，按目标路径和无扩展名文件名（不区分大小写）比对。同路径同内容：复用已有 `.meta`（`git show <分支>:<路径>.meta`），不另生成；同名不同内容：本线加功能前缀改名（`UIRaw/Atlas` 下的同名图会被 `SpritePostprocessor` 在导入时删掉，只打一条 LogError）。其余情况 `.meta` 由 Unity 生成。
1. 用资源导入命令复制源文件，保留源尺寸与 alpha。
2. **读回** TextureImporter 的实际设置，再按来源工程同一资源的设置（纹理类型、过滤、压缩、最大尺寸、mipmap）用 `set_import_settings` 调整；不照搬其他项目的像素风参数。
3. 修改图集或导入设置的序列化字段时，只改要改的字段。整体回写不完整的 `textureSettings` 会把其余字段清零。
   - `UIRaw/Atlas` 的新图默认导入成紧密网格，要改成整矩形（见[导入参数约定](#导入参数约定)）。若 `asset_set_import_settings` 预检不支持 `spriteMeshType`，用 Unity CLI `script_eval` 对指定贴图调用 `TextureImporter.ReadTextureSettings`，仅将该字段改为 `FullRect`，再用 `SetTextureSettings`、`SaveAndReimport` 应用并回读，复查实际图集效果。
   - 改已有同名切片的 rect 后必须回读：命令可能返回 applied 而 rect 没变，这时先把类型改成 Default，再一次设回 Sprite 和切片。
   - 在 Editor 外改写已导入的文件（如重做增益的 wav）后，编译不会带它重新导入，对该文件单独 `AssetDatabase.ImportAsset`。
4. 触发重新导入后，通过真实 `ResourceModule` 加载一次检查运行时纹理与 Sprite；Inspector 显示的值不证明打包后的结果。
5. 界面截图存到 `.agents/runs/<run-id>/` 或 `Temp/`，不写进 `Assets/`；同步工具在 `Assets/` 下留下的空目录连同 `.meta` 一起删除。与来源对照：来源用 `docs/design/系统/棋盘与生产/基准/tools/src.sh`（`gameview 1220 2656` 与本工程同分辨率），瞬时特效先 `timescale 0.03` 再连拍挑帧。基准编号先打开图核对画面，再裁到同一区域并排与局部放大。
   - 取图桥的 `dump` 比画面晚一帧，判断是否命中以连拍拼图（`compare_shots.py sheet`）为准，`dump` 只作参考。后台录屏（FFmpeg `gdigrab`）输出 mkv：只能强制结束的 mp4 缺 moov 头，不能播放（#275）。
   - 本工程取图用 PlayMode 测试辅助（`OfflineMergeBoardTests`，存到 `GameUnity/Library/DGame.MergeBoard.Screenshots`，目录存在才存）：`CaptureSettled(name, seconds = 10)` 等在播的非无限循环 DOTween 补间和在播的 `SpriteAnim` 帧动画都结束再拍，超时抛 `TimeoutException` 并列出仍在播的补间目标与帧动画节点；`CaptureSequence(prefix, count, interval)` 按真实时间间隔连拍 `<prefix>-01…`，目录不存在时立即返回；边断言边拍用 `ObserveFrames`（规则见[取图不拖慢断言](../../../../docs/agents/coding-standards.md#测试约束)）；取图票临时建目录，跑完删除。Timeline 画面不用 `CaptureSettled` 等（弹窗循环特效让 Director 约 92 秒才停），用连拍或等到指定 Director 时刻再拍。只等一帧的 `Capture(name)` 留给不对照的附件。Editor 外的覆盖层窗口用 MCP `capture_game_view`，`script_eval` 调 `ScreenCapture` 拍不到覆盖层。
   - 对照与取证用 `python -X utf8 .agents/scripts/compare_shots.py <子命令>`（`-h` 看参数；裁剪框写 `x,y,w,h`，合成图输出 JPEG）：`collect --run <run-id> --since <HH:MM[:SS]|10m> [--into <子目录>]` 把这之后的截图原样拷进 `.agents/runs/<run-id>/` 并打印路径；`side <图…> --crop … -o x.jpg` 并排；`zoom <图> --crop … [--scale 4] -o x.jpg` 局部放大；`sheet <图…> [--columns 4] -o x.jpg` 连拍拼图；`diff <图A> <图B> [--crop …] [-o x.jpg]` 打印差异像素数与差异包围框。`diff` 只比无损 PNG，裁剪框排除无限循环补间（选中框呼吸等）、粒子和左上角 FPS 计数。分辨率或位置不同的图（如策划版与工程）在 `side`、`sheet` 里逐图裁剪、统一高度：`side a.png@x,y,w,h b.png@x,y,w,h --height 900 -o x.jpg`，没写 `@` 的图用 `--crop`。

## 串图排查

透明区露出相邻图时，在编辑模式下用 `script_eval` 导出这张图在图集里的包内区域，不进 Play、不临时写回读脚本：

```csharp
return DGame.AtlasRegionExport.Export("MelodyGiftStand", @"<本线绝对路径>/.agents/runs/<run-id>/atlas", 8);
```

- 按无扩展名文件名在 `Assets/AssetArt/Atlas/*.spriteatlasv2` 里找图，找不到或重名时抛错并列出候选。按当前活动平台打包该图集（缓存只在 `Library`），不改图集、导入设置和资源；要看别的平台的结果先切平台，切平台须经授权。
- 输出三份文件：`<图名>-packed.png` 是包内矩形外扩 margin 像素的原样 RGBA；`<图名>-source.png` 是对齐到同一画布的源图；`<图名>.json` 记图集、活动平台、纹理尺寸与格式、包内矩形（像素坐标，原点左下）、旋转、`packingMode`、`meshType`、九宫边框、padding 和下面三个计数。
- 像素计数：`foreignAny` 是矩形内源图透明、包内 alpha > 0 的像素数；`foreignOpaque` 是其中包内 alpha ≥ 128 的，即肉眼可见的串图；`outerRingOpaque` 是矩形外第一圈 alpha ≥ 128 的像素数，即紧贴矩形的邻图或压缩块渗色，图在边缘双线性采样时会混进来。
- 图集小图一律 FullRect，`packingMode` 应为 Rectangle、旋转应为 None、`foreignOpaque` 应为 0；出现 Tight 就按[导入参数约定](#导入参数约定)改网格。`compare_shots.py zoom` 放大 packed 与 source 的同一裁剪框对照。

## 导入参数约定

`UIRaw/Atlas` 与 `UIRaw/Raw` 下的图片统一按来源工程 `UIResource`、`ItemSprite` 的主流设置导入（1326 张中例外约 10 张）：

| 参数 | 约定 |
|---|---|
| 纹理类型 | Sprite (2D and UI)，Sprite Mode 为 Single |
| Pixels Per Unit | 100 |
| sRGB | 开 |
| Mipmap | 关 |
| Read/Write | 关 |
| 过滤 | Bilinear |
| Non-Power of 2 | None |
| 最大尺寸（默认平台） | 2048 |
| 网格类型（只限 `UIRaw/Atlas`） | Full Rect |

- `UIRaw/Atlas` 不允许紧密网格：图集开着紧密打包和旋转，`Image` 又按整个矩形画，紧密网格的图会在透明处露出邻图，还可能被翻转打包、画出来上下颠倒（#717 的 `i_s_jewelrybox5`）。确需例外时在 `BundleAssetRules.cs` 里列名写原因，目前没有。`UIRaw/Raw` 不进图集，不限。
- `UIRaw/Atlas` 的源图由图集工具按 `ProjectSettings/AtlasConfig.asset` 统一处理，最终格式取图集的平台设置。文件名含排除关键词（`_Delete`，不区分大小写）的图不进图集，新迁入的要像 Raw 图一样自己加 Android 压缩设置。
- `UIRaw/Raw` 的图在 Android 上必须是压缩格式：用 `asset set_import_settings` 传 `platform=Android` 只加平台覆盖，默认 `ASTC_6x6`；放大 2 倍能看出边缘起毛、色块或发丝断续时改用 `ASTC_5x5`、`ASTC_4x4`，不改默认平台设置。自动格式和 ETC2 只压得了边长为 4 的倍数的图，其余会落成未压缩；已经压上的旧图不用补覆盖。例外名单和原因在 `BundleAssetRules.cs`。
- `UIRaw/Raw` 按父目录分包，改一张图要重下整个目录：按配置单独加载的大图每张一个子目录（`Raw/StarSchedule/<图名>/`），总是一起显示的图放同一目录（`Raw/StarDiary/`）。
- 来源工程里个别资源与上表不同（Point 过滤、PPU 80）。迁入这类资源前先确认是否有意为之；确需保留时在票里写明，并同步调整检查。

## 检查

Editor 测试程序集 `DGame.Tooling.Editor.Tests`（`GameUnity/Assets/Editor/Tests/`）守护以下七项，新增或改名素材后运行：

| 用例 | 检查内容 |
|---|---|
| `BundleAssetTests.CollectedAssetAddressesAreUnique` | 收集器均为 `AddressByFileName`；收集范围内不含扩展名的文件名唯一（不区分大小写），失败时列出重名的全部路径 |
| `BundleAssetTests.CollectedAssetsAreImportedAsTheirType` | 收集范围内没有主类型为 `DefaultAsset` 的资源（文件损坏、扩展名没有对应的导入器），失败时列出全部路径 |
| `BundleAssetTests.UiRawTexturesFollowImportConvention` | `UIRaw/Atlas`、`UIRaw/Raw` 下图片符合上表，失败时列出路径、字段、应有值和实际值 |
| `BundleAssetTests.AtlasSpritesUseFullRectMeshes` | `UIRaw/Atlas` 下图片都是整矩形网格，失败时列出路径 |
| `BundleAssetTests.RawTexturesAreCompressedOnAndroid` | `UIRaw/Raw` 下图片在 Android 上是压缩格式，例外见 `BundleAssetRules.cs` |
| `BundleAssetTests.AudioClipsFollowImportConvention` | `Audios` 下音频的格式、质量和流式符合[音频导入](#音频导入)，没有安卓单独设置，失败时列出路径、字段、应有值和实际值 |
| `BundleAssetTests.NewAudioClipGetsTheSharedQuality` | 新放进 `Audios` 的文件自动是统一格式和质量，已有 `.meta` 的不动 |

运行方式：MCP `test_run`（`mode=editor`、`filter=DGame.Tooling.Editor.Tests`、`filter-type=Assembly`），或 CLI `test run --mode editor --filter DGame.Tooling.Editor.Tests --filter-type assembly`。约定值定义在 `BundleAssetRules.cs`，其中音频的格式和质量在 `AudioImportDefaults.cs`；改约定时文档与代码一起改。

静态检查不替代运行时加载和截图证据。
