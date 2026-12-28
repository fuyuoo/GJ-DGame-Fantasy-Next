using DGame.SpineSkeleton;
using GameLogic;
using Spine;

/// <summary>角色骨骼的裁剪预留量和画面范围：拿仓库里全部角色的全部动作真播一遍，再用手写的凹形裁剪核对上限。</summary>
internal static class MergeRoleSkeletonCases
{
    private const float STEP = 1 / 15f;

    public static (string Name, Action Run)[] All() =>
    [
        (nameof(MergeRoleSkeletonCoversEveryAction), MergeRoleSkeletonCoversEveryAction),
        (nameof(MergeRoleSkeletonReservesForConcaveClips), MergeRoleSkeletonReservesForConcaveClips)
    ];

    private static void MergeRoleSkeletonCoversEveryAction()
    {
        string source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Tools/SpineSkeleton/Source"));
        string[] files = Directory.GetFiles(source, "*.json", SearchOption.AllDirectories);
        Check.True(files.Length > 0, "源目录里有角色");
        int clippers = 0;
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            var data = SkeletonReader.ReadJson(File.ReadAllText(file));
            var reserve = MergeRoleSkeleton.ClipReserve(data);
            var area = MergeRoleSkeleton.DrawnArea(data);
            int vertices = 0, indices = 0;
            foreach (var animation in data.Animations)
            {
                Play(data, animation, (corners, count, clipping) =>
                {
                    for (int i = 0; i < count; i += 2)
                    {
                        Check.True(corners[i] >= area.X && corners[i] <= area.X + area.Width && corners[i + 1] >= area.Y && corners[i + 1] <= area.Y + area.Height,
                            $"{name} 的 {animation.Name} 画到 ({corners[i]}, {corners[i + 1]})，超出 {area}");
                    }
                    vertices = Math.Max(vertices, clipping.ClippedVertices.Count / 2);
                    indices = Math.Max(indices, clipping.ClippedTriangles.Count);
                });
            }
            Check.True(vertices <= reserve.Vertices && indices <= reserve.Indices, $"{name} 裁剪输出 {vertices}、{indices} 超过预留 {reserve}");
            Check.Equal(vertices > 0, reserve.Vertices > 0, $"{name} 用到裁剪才预留");
            clippers += vertices > 0 ? 1 : 0;
        }
        Check.True(clippers > 0, "至少有一个角色用到裁剪，否则上面没有核对到预留量");
    }

    // 凹五边形不标凸，会被拆成几块；被裁的网格在裁剪槽后面，前面和结束槽后面的大网格不算。
    private static void MergeRoleSkeletonReservesForConcaveClips()
    {
        string Skeleton(string convex) => """
            {"skeleton":{"hash":"abc","spine":"4.3.26","x":0,"y":0,"width":100,"height":100},
            "bones":[{"name":"root"}],
            "slots":[{"name":"before","bone":"root","attachment":"big"},{"name":"mask","bone":"root","attachment":"mask"},
              {"name":"first","bone":"root","attachment":"small"},{"name":"last","bone":"root"},{"name":"after","bone":"root","attachment":"big"}],
            "skins":[{"name":"default","attachments":{
              "before":{"big":{"type":"mesh","hull":3,"uvs":[0,0,1,0,1,1],"triangles":[0,1,2,0,1,2,0,1,2,0,1,2],"vertices":[0,0,9,0,9,9]}},
              "mask":{"mask":{"type":"clipping","end":"last","vertexCount":5,CONVEX"vertices":[0,0,100,0,100,100,50,20,0,100]}},
              "first":{"small":{"type":"mesh","hull":3,"uvs":[0,0,1,0,1,1],"triangles":[0,1,2],"vertices":[-20,-20,130,10,40,130]}},
              "last":{"worn":{"type":"mesh","hull":3,"uvs":[0,0,1,0,1,1],"triangles":[0,1,2,0,2,1],"vertices":[0,0,9,0,9,9]}},
              "after":{"big":{"type":"mesh","hull":3,"uvs":[0,0,1,0,1,1],"triangles":[0,1,2,0,1,2,0,1,2,0,1,2],"vertices":[0,0,9,0,9,9]}}}}],
            "animations":{"wear":{"slots":{"last":{"attachment":[{"name":"worn"}]}}}}}
            """.Replace("CONVEX", convex);
        // 结束槽里动作才换上的网格最大，2 个三角形。凸：每个最多 3 + 5 个顶点；凹：拆成最多 3 块，每块 6 个顶点、4 个三角形。
        Check.Equal((16, 36), MergeRoleSkeleton.ClipReserve(SkeletonReader.ReadJson(Skeleton("\"convex\":true,"))), "凸形裁剪的预留");
        var data = SkeletonReader.ReadJson(Skeleton(""));
        var reserve = MergeRoleSkeleton.ClipReserve(data);
        Check.Equal((36, 72), reserve, "凹形裁剪的预留");
        int most = 0;
        Play(data, data.Animations.Items[0], (_, _, clipping) => most = Math.Max(most, clipping.ClippedVertices.Count / 2));
        Check.True(most > 8 && most <= reserve.Vertices, $"凹形裁剪真的拆开了，输出 {most} 个顶点不超过预留 {reserve.Vertices}");
    }

    // 从头播一遍，每一步把画出来的每个网格交给 drawn：顶点（裁剪后）、个数、裁剪器；没在裁剪时裁剪输出是空的。
    private static void Play(SkeletonData data, Animation animation, Action<float[], int, SkeletonClipping> drawn)
    {
        var skeleton = new Skeleton(data);
        var state = new AnimationState(new AnimationStateData(data));
        state.SetAnimation(0, animation, false);
        var clipping = new SkeletonClipping();
        float[] world = new float[8];
        for (float time = 0; time <= animation.Duration + STEP; time += STEP)
        {
            state.Update(time == 0 ? 0 : STEP);
            skeleton.Update(time == 0 ? 0 : STEP);
            state.Apply(skeleton);
            skeleton.UpdateWorldTransform(Physics.Update);
            var order = skeleton.DrawOrder.AppliedPose;
            for (int i = 0; i < order.Count; i++)
            {
                var slot = order.Items[i];
                switch (slot.AppliedPose.GetColor().a == 0 ? null : slot.AppliedPose.Attachment)
                {
                    case ClippingAttachment clip:
                        clipping.ClipStart(skeleton, slot, clip);
                        continue;
                    case MeshAttachment mesh:
                        int length = mesh.WorldVerticesLength;
                        Array.Resize(ref world, Math.Max(world.Length, length));
                        mesh.ComputeWorldVertices(skeleton, slot, 0, length, world, 0);
                        bool cut = clipping.IsClipping && clipping.ClipTriangles(world, mesh.Triangles, mesh.Triangles.Length, new float[length]);
                        drawn(cut ? clipping.ClippedVertices.Items : world, cut ? clipping.ClippedVertices.Count : length, clipping);
                        break;
                }
                clipping.ClipEnd(slot);
            }
            clipping.ClipEnd();
        }
    }
}
