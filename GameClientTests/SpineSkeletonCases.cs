using DGame.SpineSkeleton;
using Spine;

/// <summary>骨骼转换工具 Tools/SpineSkeleton：转换后逐值一致、核对能发现对不上、不支持的内容报出名字，用小的手写骨骼；另核对仓库里真实的源 JSON 和资源目录。</summary>
internal static class SpineSkeletonCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(SpineSkeletonConvertsAndMatches), SpineSkeletonConvertsAndMatches),
        (nameof(SpineSkeletonCheckReportsDrift), SpineSkeletonCheckReportsDrift),
        (nameof(SpineSkeletonRejectsUnsupportedFields), SpineSkeletonRejectsUnsupportedFields),
        (nameof(SpineSkeletonRejectsBrokenContent), SpineSkeletonRejectsBrokenContent),
        (nameof(SpineSkeletonNamesTheUnreadableRoleAndGoesOn), SpineSkeletonNamesTheUnreadableRoleAndGoesOn),
        (nameof(SpineSkeletonSourcesMatchTheBundle), SpineSkeletonSourcesMatchTheBundle)
    ];

    // 覆盖工具支持的每一类内容；下面的用例按原文替换出各种变体。
    private const string SKELETON = """
        {
        "skeleton": {"hash":"abc","spine":"4.3.26","x":1,"y":2,"width":30,"height":40,"images":"./","referenceScale":100,"fps":24},
        "bones": [
          {"name":"root"},
          {"name":"arm","parent":"root","x":3.5,"y":-2,"rotation":15,"length":20,"scaleX":1.5,"scaleY":0.5,"inherit":"noScale"},
          {"name":"hand","parent":"arm","x":20},
          {"name":"goal","parent":"root","x":10,"y":10}
        ],
        "slots": [
          {"name":"body","bone":"root","attachment":"body","color":"ffc4d400","blend":"additive"},
          {"name":"cloth","bone":"arm","attachment":"cloth"},
          {"name":"mask","bone":"root"}
        ],
        "constraints": [
          {"type":"ik","name":"reach","bones":["arm"],"target":"goal","mix":0.75,"bendPositive":false},
          {"type":"physics","name":"swing","bone":"hand","rotate":1,"inertia":0.4,"strength":90,"damping":0.8,"mass":2,"limit":500},
          {"type":"slider","name":"lid","bone":"goal","property":"y","local":true,"additive":true,"from":1,"to":0.5,"scale":0.1,"animation":"blink"}
        ],
        "skins": [{"name":"default","attachments":{
          "body":{"body":{"type":"mesh","path":"art/body","width":10,"height":12,"hull":3,"uvs":[0,0,1,0,1,1],"triangles":[0,1,2],"vertices":[0,0,5,0,5,5]}},
          "cloth":{"cloth":{"type":"mesh","width":8,"height":8,"uvs":[0,0,1,0,1,1],"triangles":[0,1,2],
            "vertices":[1,1,0,0,1, 2,1,4,0,0.25,2,-16,0,0.75, 1,2,0,3,1]}},
          "mask":{"mask":{"type":"clipping","end":"cloth","vertexCount":3,"convex":true,"vertices":[0,0,9,0,9,9]}}
        }}],
        "animations": {
          "idle": {
            "slots": {
              "body": {
                "rgba":[{"color":"ffffffff","curve":[0.1,1,0.2,1,0.1,0.9,0.2,0.8,0.1,0.7,0.2,0.6,0.1,1,0.2,0.5]},{"time":0.5,"color":"ff804000"}],
                "attachment":[{"name":"body"},{"time":0.25,"name":null}]
              },
              "cloth": {"alpha":[{"value":1,"curve":"stepped"},{"time":0.5,"value":0.3,"curve":[0.6,0.3,0.7,1]},{"time":1,"value":1}]}
            },
            "bones": {
              "arm": {
                "rotate":[{"curve":[0.1,2,0.4,8]},{"time":0.5,"value":10}],
                "translate":[{"x":1,"curve":[0.1,1,0.2,3,0.1,0,0.2,4]},{"time":0.5,"x":3,"y":4}],
                "scale":[{"x":0.5},{"time":0.5,"y":2}]
              }
            }
          },
          "blink": {
            "attachments": {"default":{
              "body":{"body":{"deform":[{"offset":2,"vertices":[1,-1],"curve":[0.1,0,0.2,1]},{"time":0.5}]}},
              "cloth":{"cloth":{"deform":[{"vertices":[0.5,0.5],"curve":"stepped"},{"time":0.5,"vertices":[]}]}}
            }}
          }
        }
        }
        """;

    private static string Edited(string old, string replacement)
    {
        Check.Equal(2, SKELETON.Split(old).Length, $"用例骨骼里“{old}”的切分段数");
        return SKELETON.Replace(old, replacement);
    }

    private static void SpineSkeletonConvertsAndMatches()
    {
        byte[] binary = SkeletonConverter.Convert(SKELETON);
        Check.Sequence([], SkeletonComparer.Compare(SKELETON, binary), "转换后与源 JSON 的不同");
        Check.Sequence(binary, SkeletonConverter.Convert(SKELETON), "同一份 JSON 再转一次");

        // 四类新增字段直接按读回来的值核对，不只靠比对程序自己。
        SkeletonData data = SkeletonReader.ReadBinary(binary);
        BonePose arm = data.FindBone("arm").GetSetupPose();
        Check.Sequence([1.5f, 0.5f], [arm.ScaleX, arm.ScaleY], "骨骼缩放");
        Check.Equal(Inherit.NoScale, arm.Inherit, "骨骼继承方式");
        var reach = data.FindConstraint<IkConstraintData>("reach");
        Check.Sequence(["arm", "goal"], [reach.Bones.Items[0].Name, reach.Target.Name], "反向动力学的骨骼与目标");
        Check.Equal(0.75f, reach.GetSetupPose().Mix, "反向动力学的强度");
        Check.Equal(-1, reach.GetSetupPose().BendDirection, "反向动力学的弯曲方向");
        var tint = data.FindAnimation("idle").Timelines.OfType<RGBATimeline>().Single();
        Check.Sequence([0, 1, 1, 1, 1, 0.5f, 1, 128 / 255f, 64 / 255f, 0], tint.Frames, "颜色时间轴的关键帧");

        // 比对本身能发现不同，并放过不影响画面的项。
        CheckDifference("\"x\":3.5", "\"x\":3.504", "bones");
        CheckDifference("\"time\":0.5,\"value\":10", "\"time\":0.5,\"value\":11", "animations");
        CheckDifference("\"name\":\"mask\",\"bone\":\"root\"", "\"name\":\"veil\",\"bone\":\"root\"", "slots", ("\"mask\":{\"mask\"", "\"veil\":{\"mask\""));
        CheckDifference("\"cloth\":{\"cloth\":{\"type\"", "\"cloth\":{\"scarf\":{\"type\"", "attachments", ("\"cloth\":{\"cloth\":{\"deform\"", "\"cloth\":{\"scarf\":{\"deform\""));
        string harmless = Edited("\"hash\":\"abc\"", "\"hash\":\"def\"").Replace("\"fps\":24", "\"fps\":60").Replace("\"images\":\"./\"", "\"images\":\"art/\"")
            .Replace("\"width\":10,\"height\":12,\"hull\":3", "\"width\":20,\"height\":22,\"hull\":2");
        Check.Sequence([], SkeletonComparer.Compare(harmless, binary), "校验值、帧率、图片路径、网格宽高和外轮廓点数");
    }

    private static void SpineSkeletonCheckReportsDrift()
    {
        InTemporaryFolder((folder, source, assets) =>
        {
            Check.True(folder.Check().Single().Contains("没有源 JSON"), "源目录是空的也要报");

            Write(source, "Guide/ani_guide.json", SKELETON);
            Write(source, "OrderRole/ani_role.json", SKELETON);
            CheckReport(folder, "ani_guide", "convert ani_guide", "ani_role", "convert ani_role"); // 都缺二进制

            var converted = folder.Convert(["ani_role"], assets);
            Check.Equal(null, converted.Single().Problem, "转换 ani_role 的问题");
            CheckReport(folder, "ani_guide", "convert ani_guide");
            folder.Convert(null, assets);
            Check.Sequence([], folder.Check(), "全部转换后的核对结果");

            // 别处的二进制骨骼和 JSON 不在核对范围。
            Write(assets, "UI/UIOutOfEnergy01.skel.bytes", "别的骨骼");
            Write(assets, "UI/UIOutOfEnergy01.json", "{}");
            Check.Sequence([], folder.Check(), "范围外的文件");

            Write(source, "OrderRole/ani_role.json", Edited("\"x\":3.5", "\"x\":4"));
            CheckReport(folder, "ani_role", "convert ani_role");
            folder.Convert(["ani_role"], assets);

            Write(assets, "OrderRole/ani_extra.skel.bytes", "多出来的");
            CheckReport(folder, "ani_extra", "convert ani_extra");
            File.Delete(Path.Combine(assets, "OrderRole/ani_extra.skel.bytes"));

            Write(assets, "Guide/ani_guide.json", SKELETON);
            CheckReport(folder, "ani_guide", "convert ani_guide");
        });
    }

    // 每条问题写明角色和该跑的命令：成对给出（角色、命令）。
    private static void CheckReport(SkeletonFolder folder, params string[] expected)
    {
        var problems = folder.Check();
        Check.Equal(expected.Length / 2, problems.Count, $"核对报出的条数（{string.Join("；", problems)}）");
        for (int index = 0; index < problems.Count; index++)
        {
            string name = expected[index * 2], command = expected[index * 2 + 1];
            Check.True(problems[index].Contains(name) && problems[index].EndsWith(command), $"应写明 {name} 和 {command}：{problems[index]}");
        }
    }

    private static void SpineSkeletonSourcesMatchTheBundle()
    {
        string repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        var problems = new SkeletonFolder(Path.Combine(repo, "Tools/SpineSkeleton/Source"), Path.Combine(repo, "GameUnity/Assets/BundleAssets/Actor/Spine")).Check();
        Check.True(problems.Count == 0, "角色骨骼的源 JSON 与资源目录对不上：\n" + string.Join("\n", problems));
    }

    private static void SpineSkeletonRejectsUnsupportedFields()
    {
        // 每一层各一处：多一个字段、不认识的取值或类型。
        CheckRejected("\"animations\": {", "\"events\":{}, \"animations\": {", "root.events");
        CheckRejected("\"fps\":24", "\"fps\":24,\"audio\":\"./\"", "root.skeleton.audio");
        CheckRejected("\"length\":20", "\"length\":20,\"shearX\":5", "root.bones[arm].shearX");
        CheckRejected("\"noScale\"", "\"sideways\"", "root.bones[arm].inherit = sideways");
        CheckRejected("\"blend\":\"additive\"", "\"dark\":\"102030\"", "root.slots[body].dark");
        CheckRejected("\"blend\":\"additive\"", "\"blend\":\"1\"", "root.slots[body].blend = 1");
        CheckRejected("ffc4d400", "ffc4d4", "root.slots[body].color = ffc4d4");
        CheckRejected("\"mix\":0.75", "\"softness\":3", "root.constraints[reach].softness");
        CheckRejected("\"limit\":500", "\"wind\":1", "root.constraints[swing].wind");
        CheckRejected("\"additive\":true", "\"loop\":true", "root.constraints[lid].loop");
        CheckRejected("\"property\":\"y\"", "\"property\":\"shearX\"", "root.constraints[lid].property = shearX");
        CheckRejected("\"type\":\"physics\"", "\"type\":\"transform\"", "约束类型：root.constraints[swing] = transform");
        CheckRejected("{\"name\":\"default\",", "{\"name\":\"default\",\"bones\":[\"arm\"],", "root.skins[default].bones");
        CheckRejected("\"skins\": [", "\"skins\": [{\"name\":\"winter\",\"attachments\":{}},", "winter");
        CheckRejected("\"hull\":3", "\"color\":\"ffffffff\"", "root.skins[default].attachments.body.body.color");
        CheckRejected("\"convex\":true", "\"inverse\":true", "root.skins[default].attachments.mask.mask.inverse");
        CheckRejected("\"type\":\"clipping\"", "\"type\":\"point\"", "附件类型：root.skins[default].attachments.mask.mask = point");
        CheckRejected("\"type\":\"clipping\",", "", "附件类型：root.skins[default].attachments.mask.mask = region");
        CheckRejected("\"idle\": {", "\"idle\": {\"drawOrder\":[],", "root.animations.idle.drawOrder");
        CheckRejected("\"alpha\":[", "\"rgb\":[", "root.animations.idle.slots.cloth.rgb");
        CheckRejected("\"scale\":[", "\"shear\":[", "root.animations.idle.bones.arm.shear");
        CheckRejected("{\"deform\":[{\"offset\"", "{\"sequence\":[],\"deform\":[{\"offset\"", "root.animations.blink.attachments.default.body.body.sequence");
        // 每种时间轴的关键帧
        CheckRejected("{\"time\":0.25,", "{\"time\":0.25,\"delay\":1,", "attachment[1].delay");
        CheckRejected("\"value\":0.3", "\"value\":0.3,\"color\":\"ffffffff\"", "alpha[1].color");
        CheckRejected("\"color\":\"ff804000\"", "\"color\":\"ff804000\",\"dark\":\"000000\"", "rgba[1].dark");
        CheckRejected("\"color\":\"ff804000\"", "\"color\":\"red\"", "rgba[1].color = red");
        CheckRejected("\"value\":10", "\"angle\":10", "rotate[1].angle");
        CheckRejected("\"x\":3,\"y\":4", "\"x\":3,\"z\":4", "translate[1].z");
        CheckRejected("\"y\":2}]", "\"value\":2}]", "scale[1].value");
        CheckRejected("\"vertices\":[]", "\"vertices\":[],\"skin\":\"default\"", "deform[1].skin");
        CheckRejected("\"value\":1,\"curve\":\"stepped\"", "\"value\":1,\"curve\":\"smooth\"", "alpha[0].curve = smooth");
        CheckRejected("[0.1,2,0.4,8]", "[0.1,2,0.4,8,0.5]", "rotate[0].curve");
    }

    private static void SpineSkeletonRejectsBrokenContent()
    {
        CheckRejected("\"triangles\":[0,1,2],\"vertices\":[0,0,5", "\"triangles\":[0,1],\"vertices\":[0,0,5", "root.skins[default].attachments.body.body.triangles", "3 的倍数");
        // 重复的键：后一个会悄悄盖掉前一个。
        CheckRejected("\"animations\": {", "\"animations\": {\"blink\":{},", "root.animations.blink", "重复");
        CheckRejected("\"mask\":{\"mask\":{", "\"mask\":{\"mask\":{},\"mask\":{", "root.skins[default].attachments.mask.mask", "重复");
        CheckRejected("\"x\":3.5", "\"x\":1,\"x\":3.5", "root.bones[arm].x", "重复");
        // 画面范围按骨骼头的宽高算，没有就算不出来。
        CheckRejected("\"width\":30,", "", "root.skeleton.width", "缺少字段");
        CheckRejected("\"height\":40,", "", "root.skeleton.height", "缺少字段");
        CheckRejected("\"width\":30", "\"width\":0", "root.skeleton.width = 0");
        CheckRejected("\"height\":40", "\"height\":-40", "root.skeleton.height = -40");
    }

    // 一份读不了：报出是哪个角色，其余照常转换、照常核对。
    private static void SpineSkeletonNamesTheUnreadableRoleAndGoesOn()
    {
        var broken = new[]
        {
            ("只有半份", SKELETON[..(SKELETON.Length / 2)]),
            ("读回来错位", Edited("\"vertexCount\":3,\"convex\":true,\"vertices\":[0,0,9,0,9,9]", "\"vertexCount\":300,\"convex\":true,\"vertices\":[0,0,0,0,0,0]"))
        };
        foreach (var (what, json) in broken)
        {
            InTemporaryFolder((folder, source, assets) =>
            {
                Write(source, "Guide/ani_guide.json", json);
                Write(source, "OrderRole/ani_role.json", SKELETON);
                var results = folder.Convert(null, assets);
                Check.Sequence(["ani_guide", "ani_role"], results.Select(result => result.Name), $"{what}：转换结果");
                Check.Sequence([true, false], results.Select(result => result.Problem != null), $"{what}：只有坏的那份有问题");
                Check.Sequence(["ani_role.skel.bytes"], Directory.GetFiles(assets, "*", SearchOption.AllDirectories).Select(Path.GetFileName), $"{what}：写出的文件");
                CheckReport(folder, "ani_guide", "convert ani_guide");
            });
        }
    }

    private static void CheckRejected(string old, string replacement, string where, string reason = "支持")
    {
        InTemporaryFolder((folder, source, assets) =>
        {
            Write(source, "OrderRole/ani_role.json", Edited(old, replacement));
            string problem = folder.Convert(null, assets).Single().Problem;
            Check.True(problem != null && problem.Contains(reason) && problem.Contains(where), $"应报出 {where} {reason}：{problem ?? "没有报错"}");
            Check.Equal(0, Directory.GetFiles(assets, "*", SearchOption.AllDirectories).Length, $"{where} 报错时写出的文件数");
        });
    }

    private static void InTemporaryFolder(Action<SkeletonFolder, string, string> run)
    {
        var root = Directory.CreateTempSubdirectory("spine-skeleton-");
        try
        {
            string source = root.CreateSubdirectory("Source").FullName;
            string assets = root.CreateSubdirectory("Assets").FullName;
            run(new SkeletonFolder(source, assets), source, assets);
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static void Write(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    private static void CheckDifference(string old, string replacement, string where, params (string Old, string New)[] more)
    {
        string changed = Edited(old, replacement);
        foreach (var (from, to) in more)
            changed = changed.Replace(from, to);
        var differences = SkeletonComparer.Compare(SKELETON, SkeletonConverter.Convert(changed));
        Check.True(differences.Any(difference => difference.Contains(where)), $"“{old}”换成“{replacement}”后没有报出 {where} 的不同：{string.Join("；", differences)}");
    }
}
