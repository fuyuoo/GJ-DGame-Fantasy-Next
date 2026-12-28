using Spine;

namespace DGame.SpineSkeleton;

/// <summary>
/// Spine 4.3 骨骼 JSON 转二进制，写入顺序对应 SkeletonBinary.ReadSkeletonData。
/// 只支持本工程角色用到的内容，每一层都核对字段名，遇到其他字段、取值或类型抛 <see cref="SkeletonException"/>。
/// 结果是确定的：同一份 JSON 每次转换逐字节相同。
/// </summary>
public sealed class SkeletonConverter
{
    private const string DEFAULT_SKIN = "default";
    private const uint NO_DARK_COLOR = 0xffffffff;

    // 二进制里先是字符串表，后是引用它的正文，所以正文单独写，最后拼上。
    private readonly BinaryOutput _body = new();
    private readonly List<string> _strings = [];
    private readonly Dictionary<string, int> _stringIndices = [];
    private readonly List<JsonMap> _sliders = [];

    private Dictionary<string, int> _bones;
    private Dictionary<string, int> _slots;

    private SkeletonConverter()
    {
    }

    public static byte[] Convert(string json)
    {
        var root = JsonMap.Parse(json).Only("skeleton", "bones", "slots", "constraints", "skins", "animations");
        return new SkeletonConverter().Write(root);
    }

    private byte[] Write(JsonMap root)
    {
        var constraints = root.Has("constraints") ? root.Maps("constraints") : [];
        var animations = root.Map("animations");
        WriteBones(root.Maps("bones"));
        WriteSlots(root.Maps("slots"));
        WriteConstraints(constraints);
        WriteSkins(root);
        _body.VarInt(0); // 事件
        WriteAnimations(animations);
        WriteSliderAnimations(Index(animations.Keys, animations.Path));

        var output = new BinaryOutput();
        WriteHeader(output, root.Map("skeleton"));
        output.VarInt(_strings.Count);
        foreach (string text in _strings)
            output.Text(text);
        output.Append(_body);
        return output.ToArray();
    }

    // 校验值、图片路径和帧率不影响画面，不写入。
    private static void WriteHeader(BinaryOutput output, JsonMap skeleton)
    {
        skeleton.Only("hash", "spine", "x", "y", "width", "height", "images", "referenceScale", "fps");
        output.Floats([0, 0]); // 校验值，8 字节
        output.Text(skeleton.Text("spine"));
        output.Float(skeleton.Number("x", 0));
        output.Float(skeleton.Number("y", 0));
        foreach (string side in new[] { "width", "height" }) // 运行时按宽高算画面范围，用作除数
        {
            float size = skeleton.Number(side);
            output.Float(size > 0 ? size : throw skeleton.Unsupported(side, size));
        }
        output.Float(skeleton.Number("referenceScale", 100));
        output.Byte(0); // 不含编辑器用的附加数据
    }

    private void WriteBones(List<JsonMap> bones)
    {
        _bones = Index(bones.Select(bone => bone.Text("name")), "root.bones");
        _body.VarInt(bones.Count);
        for (int index = 0; index < bones.Count; index++)
        {
            JsonMap bone = bones[index].Only("name", "parent", "x", "y", "rotation", "length", "scaleX", "scaleY", "inherit");
            _body.Text(bone.Text("name"));
            if (index > 0)
                _body.VarInt(Find(_bones, bone, "parent"));
            else if (bone.Has("parent"))
                throw bone.Unsupported("parent", bone.Text("parent"));
            _body.Float(bone.Number("rotation", 0));
            _body.Float(bone.Number("x", 0));
            _body.Float(bone.Number("y", 0));
            _body.Float(bone.Number("scaleX", 1));
            _body.Float(bone.Number("scaleY", 1));
            _body.Floats([0, 0]); // 斜切
            _body.Byte(bone.Choice<Inherit>("inherit"));
            _body.Float(bone.Number("length", 0));
            _body.Byte(0); // 不限定皮肤
        }
    }

    private void WriteSlots(List<JsonMap> slots)
    {
        _slots = Index(slots.Select(slot => slot.Text("name")), "root.slots");
        _body.VarInt(slots.Count);
        foreach (JsonMap slot in slots)
        {
            slot.Only("name", "bone", "attachment", "color", "blend");
            _body.Text(slot.Text("name"));
            _body.VarInt(Find(_bones, slot, "bone"));
            _body.Color(slot.Has("color") ? slot.Color("color") : 0xffffffff);
            _body.Color(NO_DARK_COLOR);
            WriteReference(slot.OptionalText("attachment"));
            _body.VarInt(slot.Choice<BlendMode>("blend"));
        }
    }

    private void WriteConstraints(List<JsonMap> constraints)
    {
        Index(constraints.Select(constraint => constraint.Text("name")), "root.constraints");
        _body.VarInt(constraints.Count);
        foreach (JsonMap constraint in constraints)
        {
            _body.Text(constraint.Text("name"));
            switch (constraint.Text("type"))
            {
                case "ik":
                    WriteIk(constraint);
                    break;
                case "physics":
                    WritePhysics(constraint);
                    break;
                case "slider":
                    WriteSlider(constraint);
                    break;
                default:
                    throw new SkeletonException($"不支持的约束类型：{constraint.Path} = {constraint.Text("type")}");
            }
        }
    }

    private void WriteIk(JsonMap ik)
    {
        const int BEND_NEGATIVE = 4, HAS_MIX = 32, MIX_VALUE = 64;
        ik.Only("type", "name", "bones", "target", "mix", "bendPositive");
        _body.Byte(SkeletonBinary.CONSTRAINT_IK);
        var bones = ik.List("bones");
        _body.VarInt(bones.Count);
        foreach (object bone in bones)
            _body.VarInt(Find(_bones, bone as string, $"{ik.Path}.bones"));
        _body.VarInt(Find(_bones, ik, "target"));
        _body.Byte((ik.Flag("bendPositive", true) ? 0 : BEND_NEGATIVE) | HAS_MIX | MIX_VALUE);
        _body.Float(ik.Number("mix", 1));
    }

    private void WritePhysics(JsonMap physics)
    {
        const int HAS_ROTATE = 8, HAS_LIMIT = 64, HAS_MASS = 128, HAS_MIX = 128, STEPS_PER_SECOND = 60;
        physics.Only("type", "name", "bone", "rotate", "inertia", "strength", "damping", "mass", "limit");
        _body.Byte(SkeletonBinary.CONSTRAINT_PHYSICS);
        _body.VarInt(Find(_bones, physics, "bone"));
        _body.Byte(HAS_ROTATE | HAS_LIMIT | HAS_MASS);
        _body.Float(physics.Number("rotate", 0));
        _body.Float(physics.Number("limit", 5000));
        _body.Byte(STEPS_PER_SECOND);
        _body.Float(physics.Number("inertia", 0.5f));
        _body.Float(physics.Number("strength", 100));
        _body.Float(physics.Number("damping", 0.85f));
        _body.Float(1f / physics.Number("mass", 1));
        _body.Floats([0, 0]); // 风、重力
        _body.Byte(HAS_MIX);
        _body.Float(1);
    }

    // 播放的动画写在全部动画之后，见 WriteSliderAnimations。
    private void WriteSlider(JsonMap slider)
    {
        const int ADDITIVE = 4, HAS_MIX = 16, HAS_BONE = 64, LOCAL = 128;
        slider.Only("type", "name", "bone", "property", "local", "additive", "from", "to", "scale", "animation");
        _body.Byte(SkeletonBinary.CONSTRAINT_SLIDER);
        _body.Byte((slider.Flag("additive", false) ? ADDITIVE : 0) | HAS_MIX | HAS_BONE | (slider.Flag("local", false) ? LOCAL : 0));
        _body.VarInt(Find(_bones, slider, "bone"));
        _body.Float(slider.Number("from", 0));
        string property = slider.Text("property");
        _body.Byte(property switch
        {
            "rotate" => 0,
            "x" => 1,
            "y" => 2,
            "scaleX" => 3,
            "scaleY" => 4,
            "shearY" => 5,
            _ => throw slider.Unsupported("property", property)
        });
        _body.Float(slider.Number("to", 0));
        _body.Float(slider.Number("scale", 1));
        _sliders.Add(slider);
    }

    private void WriteSliderAnimations(Dictionary<string, int> animations)
    {
        foreach (JsonMap slider in _sliders)
            _body.VarInt(Find(animations, slider, "animation"));
    }

    private void WriteSkins(JsonMap root)
    {
        var skins = root.Maps("skins");
        if (skins.Count != 1 || skins[0].Text("name") != DEFAULT_SKIN)
            throw new SkeletonException($"只支持一个名为 {DEFAULT_SKIN} 的皮肤：root.skins = {string.Join("、", skins.Select(skin => skin.Text("name")))}");
        JsonMap slots = skins[0].Only("name", "attachments").Map("attachments");
        _body.VarInt(slots.Count);
        foreach (string slot in slots.Keys)
        {
            JsonMap attachments = slots.Map(slot);
            _body.VarInt(Find(_slots, slot, slots.Path));
            _body.VarInt(attachments.Count);
            foreach (string name in attachments.Keys)
            {
                WriteReference(name);
                WriteAttachment(name, attachments.Map(name));
            }
        }
        _body.VarInt(0); // 其他皮肤
    }

    private void WriteAttachment(string name, JsonMap attachment)
    {
        string type = attachment.OptionalText("type") ?? "region";
        switch (type)
        {
            case "mesh":
                WriteMesh(name, attachment);
                break;
            case "clipping":
                WriteClipping(attachment);
                break;
            default: // 要收别的能画出来的附件（region），也要改 MergeRoleSkeleton.ClipReserve
                throw new SkeletonException($"不支持的附件类型：{attachment.Path} = {type}");
        }
    }

    private void WriteMesh(string name, JsonMap mesh)
    {
        const int HAS_PATH = 16, WEIGHTED = 128;
        mesh.Only("type", "path", "width", "height", "uvs", "triangles", "vertices", "hull");
        float[] uvs = mesh.Numbers("uvs");
        float[] triangles = mesh.Numbers("triangles");
        float[] vertices = mesh.Numbers("vertices");
        string path = mesh.OptionalText("path") ?? name;
        if (triangles.Length % 3 != 0)
            throw new SkeletonException($"三角形下标的个数不是 3 的倍数：{mesh.Path}.triangles 有 {triangles.Length} 个");
        // 二进制不存三角形数，由外轮廓点数反推；外轮廓只有编辑器用，所以按三角形数算，不用 JSON 里的 hull。
        int hull = uvs.Length - 2 - triangles.Length / 3;
        if (hull < 0)
            throw new SkeletonException($"三角形太多，二进制放不下：{mesh.Path}.triangles");
        bool weighted = vertices.Length != uvs.Length;
        _body.Byte((int)AttachmentType.Mesh | (path != name ? HAS_PATH : 0) | (weighted ? WEIGHTED : 0));
        if (path != name)
            WriteReference(path);
        _body.VarInt(hull);
        WriteVertices(vertices, uvs.Length / 2, weighted, mesh);
        _body.Floats(uvs);
        foreach (float corner in triangles)
            _body.VarInt((int)corner);
        _body.VarInt(0); // 没有别的插槽共用它的时间轴
    }

    private void WriteClipping(JsonMap clipping)
    {
        const int WEIGHTED = 16, CONVEX = 32;
        clipping.Only("type", "end", "vertexCount", "vertices", "convex"); // 要收反向裁剪（inverse），客户端 MergeRoleSkeleton.ClipReserve 的预留量也要改
        int count = (int)clipping.Number("vertexCount");
        float[] vertices = clipping.Numbers("vertices");
        bool weighted = vertices.Length != count * 2;
        _body.Byte((int)AttachmentType.Clipping | (weighted ? WEIGHTED : 0) | (clipping.Flag("convex", false) ? CONVEX : 0));
        _body.VarInt(Find(_slots, clipping, "end"));
        WriteVertices(vertices, count, weighted, clipping);
    }

    // 带权重的顶点在 JSON 里是一串：骨骼数，然后每根骨骼的序号、x、y、权重。
    private void WriteVertices(float[] vertices, int count, bool weighted, JsonMap owner)
    {
        _body.VarInt(count);
        if (!weighted)
        {
            _body.Floats(vertices);
            return;
        }
        var weights = new BinaryOutput();
        int indexCount = 0;
        for (int at = 0; at < vertices.Length;)
        {
            int bones = (int)vertices[at++];
            if (at + bones * 4 > vertices.Length)
                throw new SkeletonException($"顶点权重不完整：{owner.Path}.vertices");
            weights.VarInt(bones);
            indexCount += 1 + bones;
            for (int end = at + bones * 4; at < end; at += 4)
            {
                weights.VarInt((int)vertices[at]);
                weights.Floats(vertices.Skip(at + 1).Take(3));
            }
        }
        _body.VarInt(indexCount);
        _body.Append(weights);
    }

    private void WriteAnimations(JsonMap animations)
    {
        _body.VarInt(animations.Count);
        foreach (string name in animations.Keys)
        {
            // 要收改绘制顺序的动画（drawOrder），客户端 MergeRoleSkeleton.ClipReserve 也要改：它按原始顺序找被裁的网格
            JsonMap animation = animations.Map(name).Only("slots", "bones", "attachments");
            _body.Text(name);
            _body.VarInt(0); // 时间轴数，读取时只用来预留容量
            WriteSlotTimelines(animation.OptionalMap("slots"));
            WriteBoneTimelines(animation.OptionalMap("bones"));
            for (int kind = 0; kind < 5; kind++)
                _body.VarInt(0); // 反向动力学、变换、路径、物理、滑杆的时间轴
            WriteDeformTimelines(animation.OptionalMap("attachments"));
            _body.VarInt(0); // 绘制顺序
            _body.VarInt(0); // 分组绘制顺序
            _body.VarInt(0); // 事件
        }
    }

    private void WriteSlotTimelines(JsonMap slots)
    {
        _body.VarInt(slots.Count);
        foreach (string slot in slots.Keys)
        {
            JsonMap timelines = slots.Map(slot);
            _body.VarInt(Find(_slots, slot, slots.Path));
            _body.VarInt(timelines.Count);
            foreach (string type in timelines.Keys)
            {
                switch (type)
                {
                    case "attachment":
                        WriteAttachmentTimeline(Frames(timelines, type, "time", "name"));
                        break;
                    case "alpha":
                        WriteCurveTimeline(SkeletonBinary.SLOT_ALPHA, 1, Frames(timelines, type, "time", "value", "curve"),
                            frame => _body.Byte((int)Math.Round(frame.Number("value", 0) * 255)));
                        break;
                    case "rgba":
                        WriteCurveTimeline(SkeletonBinary.SLOT_RGBA, 4, Frames(timelines, type, "time", "color", "curve"),
                            frame => _body.Color(frame.Color("color")));
                        break;
                    default:
                        throw UnsupportedTimeline(timelines, type);
                }
            }
        }
    }

    private void WriteAttachmentTimeline(List<JsonMap> frames)
    {
        _body.Byte(SkeletonBinary.SLOT_ATTACHMENT);
        _body.VarInt(frames.Count);
        foreach (JsonMap frame in frames)
        {
            _body.Float(frame.Number("time", 0));
            WriteReference(frame.OptionalText("name"));
        }
    }

    private void WriteBoneTimelines(JsonMap bones)
    {
        _body.VarInt(bones.Count);
        foreach (string bone in bones.Keys)
        {
            JsonMap timelines = bones.Map(bone);
            _body.VarInt(Find(_bones, bone, bones.Path));
            _body.VarInt(timelines.Count);
            foreach (string type in timelines.Keys)
            {
                switch (type)
                {
                    case "rotate":
                        WriteCurveTimeline(SkeletonBinary.BONE_ROTATE, 1, Frames(timelines, type, "time", "value", "curve"),
                            frame => _body.Float(frame.Number("value", 0)));
                        break;
                    case "translate":
                        WritePairTimeline(SkeletonBinary.BONE_TRANSLATE, Frames(timelines, type, "time", "x", "y", "curve"), 0);
                        break;
                    case "scale":
                        WritePairTimeline(SkeletonBinary.BONE_SCALE, Frames(timelines, type, "time", "x", "y", "curve"), 1);
                        break;
                    default:
                        throw UnsupportedTimeline(timelines, type);
                }
            }
        }
    }

    private void WritePairTimeline(int type, List<JsonMap> frames, float fallback)
    {
        WriteCurveTimeline(type, 2, frames, frame =>
        {
            _body.Float(frame.Number("x", fallback));
            _body.Float(frame.Number("y", fallback));
        });
    }

    // 每帧写时间和值，从第二帧起再写上一帧到这一帧的曲线。
    private void WriteCurveTimeline(int type, int channels, List<JsonMap> frames, Action<JsonMap> writeValue)
    {
        _body.Byte(type);
        _body.VarInt(frames.Count);
        _body.VarInt(BezierCount(frames, channels));
        for (int index = 0; index < frames.Count; index++)
        {
            _body.Float(frames[index].Number("time", 0));
            writeValue(frames[index]);
            if (index > 0)
                WriteCurve(frames[index - 1], channels);
        }
    }

    private void WriteDeformTimelines(JsonMap skins)
    {
        _body.VarInt(skins.Count);
        foreach (string skin in skins.Keys)
        {
            if (skin != DEFAULT_SKIN)
                throw new SkeletonException($"不支持的皮肤：{skins.Path}.{skin}");
            JsonMap slots = skins.Map(skin);
            _body.VarInt(0); // 皮肤序号
            _body.VarInt(slots.Count);
            foreach (string slot in slots.Keys)
            {
                JsonMap attachments = slots.Map(slot);
                _body.VarInt(Find(_slots, slot, slots.Path));
                _body.VarInt(attachments.Count);
                foreach (string name in attachments.Keys)
                {
                    JsonMap timelines = attachments.Map(name).Only("deform");
                    WriteReference(name);
                    WriteDeformTimeline(Frames(timelines, "deform", "time", "offset", "vertices", "curve"));
                }
            }
        }
    }

    // 时间在顶点前面，曲线夹在下一帧的时间和顶点之间，与其他时间轴不同。
    private void WriteDeformTimeline(List<JsonMap> frames)
    {
        _body.Byte(SkeletonBinary.ATTACHMENT_DEFORM);
        _body.VarInt(frames.Count);
        _body.VarInt(BezierCount(frames, 1));
        for (int index = 0; index < frames.Count; index++)
        {
            JsonMap frame = frames[index];
            _body.Float(frame.Number("time", 0));
            if (index > 0)
                WriteCurve(frames[index - 1], 1);
            float[] vertices = frame.Has("vertices") ? frame.Numbers("vertices") : [];
            _body.VarInt(vertices.Length);
            if (vertices.Length > 0)
            {
                _body.VarInt((int)frame.Number("offset", 0));
                _body.Floats(vertices);
            }
        }
    }

    private static List<JsonMap> Frames(JsonMap timelines, string type, params string[] fields)
    {
        var frames = timelines.Maps(type);
        if (frames.Count == 0)
            throw new SkeletonException($"时间轴没有关键帧：{timelines.Path}.{type}");
        foreach (JsonMap frame in frames)
            frame.Only(fields);
        return frames;
    }

    // 最后一帧之后没有区间，它的曲线不起作用。
    private static int BezierCount(List<JsonMap> frames, int channels)
    {
        return frames.SkipLast(1).Count(frame => frame.OptionalList("curve") != null) * channels;
    }

    private void WriteCurve(JsonMap frame, int channels)
    {
        if (!frame.Has("curve"))
        {
            _body.Byte(SkeletonBinary.CURVE_LINEAR);
            return;
        }
        if (frame.OptionalList("curve") == null)
        {
            if (frame.Text("curve") != "stepped")
                throw frame.Unsupported("curve", frame.Text("curve"));
            _body.Byte(SkeletonBinary.CURVE_STEPPED);
            return;
        }
        float[] points = frame.Numbers("curve");
        if (points.Length != channels * 4)
            throw frame.Unsupported("curve", $"{points.Length} 个数，应为 {channels * 4} 个");
        _body.Byte(SkeletonBinary.CURVE_BEZIER);
        _body.Floats(points);
    }

    /// <summary>写字符串表里的序号，0 表示没有。</summary>
    private void WriteReference(string text)
    {
        if (text == null)
        {
            _body.VarInt(0);
            return;
        }
        if (!_stringIndices.TryGetValue(text, out int index))
        {
            _stringIndices[text] = index = _strings.Count;
            _strings.Add(text);
        }
        _body.VarInt(index + 1);
    }

    private static Dictionary<string, int> Index(IEnumerable<string> names, string path)
    {
        var indices = new Dictionary<string, int>();
        foreach (string name in names)
        {
            if (!indices.TryAdd(name, indices.Count))
                throw new SkeletonException($"重名：{path}.{name}");
        }
        return indices;
    }

    private static int Find(Dictionary<string, int> indices, JsonMap owner, string key) => Find(indices, owner.Text(key), $"{owner.Path}.{key}");

    private static int Find(Dictionary<string, int> indices, string name, string path)
    {
        return name != null && indices.TryGetValue(name, out int index) ? index : throw new SkeletonException($"找不到引用的名字：{path} = {name}");
    }

    private static SkeletonException UnsupportedTimeline(JsonMap timelines, string type) => new($"不支持的时间轴：{timelines.Path}.{type}");
}
