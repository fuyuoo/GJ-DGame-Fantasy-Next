using DGame.SpineSkeleton;
using Spine;

/// <summary>骨骼转换工具 Tools/SpineSkeleton：转换后逐值一致、核对能发现对不上、不支持的内容报出名字。用小的手写骨骼，不读工程资源。</summary>
internal static class SpineSkeletonCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(SpineSkeletonConvertsAndMatches), SpineSkeletonConvertsAndMatches)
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

    private static void CheckDifference(string old, string replacement, string where, params (string Old, string New)[] more)
    {
        string changed = Edited(old, replacement);
        foreach (var (from, to) in more)
            changed = changed.Replace(from, to);
        var differences = SkeletonComparer.Compare(SKELETON, SkeletonConverter.Convert(changed));
        Check.True(differences.Any(difference => difference.Contains(where)), $"“{old}”换成“{replacement}”后没有报出 {where} 的不同：{string.Join("；", differences)}");
    }
}
