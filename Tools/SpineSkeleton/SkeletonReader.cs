using Spine;

namespace DGame.SpineSkeleton;

/// <summary>用 Spine 自己的读取器读两种格式，不需要图集：附件只记名字。坐标不缩放。</summary>
public static class SkeletonReader
{
    public static SkeletonData ReadJson(string json) => new SkeletonJson(new NameOnlyLoader()).ReadSkeletonData(new StringReader(json));

    public static SkeletonData ReadBinary(byte[] binary) => new SkeletonBinary(new NameOnlyLoader()).ReadSkeletonData(new MemoryStream(binary));

    // 做法参照 Spine 编辑器插件的 AtlasRequirementLoader。
    private sealed class NameOnlyLoader : AttachmentLoader
    {
        public RegionAttachment NewRegionAttachment(Skin skin, string placeholder, string name, string path, Sequence sequence) => new(name, sequence);

        public MeshAttachment NewMeshAttachment(Skin skin, string placeholder, string name, string path, Sequence sequence) => new(name, sequence);

        public BoundingBoxAttachment NewBoundingBoxAttachment(Skin skin, string placeholder, string name) => new(name);

        public PathAttachment NewPathAttachment(Skin skin, string placeholder, string name) => new(name);

        public PointAttachment NewPointAttachment(Skin skin, string placeholder, string name) => new(name);

        public ClippingAttachment NewClippingAttachment(Skin skin, string placeholder, string name) => new(name);
    }
}
