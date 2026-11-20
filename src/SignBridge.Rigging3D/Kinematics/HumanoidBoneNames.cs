namespace SignBridge.Rigging3D.Kinematics;

/// <summary>
/// Canonical Mixamo / Ready Player Me humanoid skeleton bone names verified against <c>brunette-t.glb</c> in Spike B.
/// </summary>
public static class HumanoidBoneNames
{
    public const string Hips = "Hips";
    public const string Spine = "Spine";
    public const string Spine1 = "Spine1";
    public const string Spine2 = "Spine2";
    public const string Neck = "Neck";
    public const string Head = "Head";

    public const string LeftShoulder = "LeftShoulder";
    public const string LeftArm = "LeftArm";
    public const string LeftForeArm = "LeftForeArm";
    public const string LeftHand = "LeftHand";

    public const string RightShoulder = "RightShoulder";
    public const string RightArm = "RightArm";
    public const string RightForeArm = "RightForeArm";
    public const string RightHand = "RightHand";

    public static IReadOnlyList<string> LeftHandBoneNames { get; } = BuildHandBoneNames("LeftHand");

    public static IReadOnlyList<string> RightHandBoneNames { get; } = BuildHandBoneNames("RightHand");

    public static IReadOnlyList<string> AllUpperBodyAndHandBones { get; } = BuildAllUpperBodyAndHandBones();

    private static string[] BuildHandBoneNames(string handPrefix)
    {
        string[] fingers = ["Thumb", "Index", "Middle", "Ring", "Pinky"];
        string[] result = new string[15];
        int idx = 0;

        foreach (string finger in fingers)
        {
            for (int phalanx = 1; phalanx <= 3; phalanx++)
            {
                result[idx++] = $"{handPrefix}{finger}{phalanx}";
            }
        }

        return result;
    }

    private static string[] BuildAllUpperBodyAndHandBones()
    {
        return
        [
            Hips,
            Spine,
            Spine1,
            Spine2,
            Neck,
            Head,
            LeftShoulder,
            LeftArm,
            LeftForeArm,
            LeftHand,
            .. LeftHandBoneNames,
            RightShoulder,
            RightArm,
            RightForeArm,
            RightHand,
            .. RightHandBoneNames,
        ];
    }
}
