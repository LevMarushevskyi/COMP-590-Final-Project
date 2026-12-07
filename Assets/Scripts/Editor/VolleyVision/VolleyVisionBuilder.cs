#if UNITY_EDITOR
using System.IO;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;


public static class VolleyVisionBuilder
{
    const string PrefabDir = "Assets/Prefabs/Characters";
    const float RunSpeed = 3.5f;
    static readonly Vector3 ReleasePointLocal = new Vector3(0f, 2.3f, 0.15f);

    static readonly (string name, Vector3 pos)[] OpponentSpots =
    {
        ("Opponent_Blocker",    new Vector3(-3.0f, 0f, 0.6f)),
        ("Opponent_OffBlocker", new Vector3( 1.0f, 0f, 1.2f)),
        ("Opponent_Line",       new Vector3(-3.8f, 0f, 6.0f)),
        ("Opponent_Deep",       new Vector3(-0.5f, 0f, 8.0f)),
        ("Opponent_Cross",      new Vector3( 3.0f, 0f, 5.0f)),
    };

    static readonly Vector3 StartMarkPos = new Vector3(-3.0f, 0.11f, -5.5f);

    [MenuItem("Tools/VolleyVision/1. Set Up Characters From Selected Model")]
    static void SetUpCharacters()
    {
        string modelPath = AssetDatabase.GetAssetPath(Selection.activeObject);
        if (string.IsNullOrEmpty(modelPath) || !modelPath.ToLower().EndsWith(".fbx"))
        {
            EditorUtility.DisplayDialog("VolleyVision", "Select the Mixamo character FBX (the one downloaded With Skin) in the Project window first.", "OK");
            return;
        }

        string folder = Path.GetDirectoryName(modelPath).Replace('\\', '/');
        var otherFbx = AssetDatabase.FindAssets("t:Model", new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p => p.ToLower().EndsWith(".fbx") && p != modelPath)
            .ToArray();

        // Character: humanoid, makes its own avatar.
        var mainImporter = (ModelImporter)AssetImporter.GetAtPath(modelPath);
        mainImporter.animationType = ModelImporterAnimationType.Human;
        mainImporter.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        mainImporter.SaveAndReimport();
        var avatar = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Avatar>().FirstOrDefault();
        if (avatar == null || !avatar.isHuman)
        {
            EditorUtility.DisplayDialog("VolleyVision", "Couldn't make a humanoid avatar from that model. Is it a rigged Mixamo character?", "OK");
            return;
        }

        foreach (var path in otherFbx)
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(path);
            imp.animationType = ModelImporterAnimationType.Human;
            imp.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            imp.sourceAvatar = avatar;
            bool loop = Has(path, "idle") || Has(path, "run");
            var clips = imp.defaultClipAnimations;
            foreach (var c in clips)
            {
                c.loopTime = loop;
                c.lockRootRotation = true;
                c.lockRootHeightY = true;
                c.lockRootPositionXZ = true;
                c.keepOriginalOrientation = true;
                c.keepOriginalPositionY = true;
                c.keepOriginalPositionXZ = true;
            }
            imp.clipAnimations = clips;
            imp.SaveAndReimport();
        }

        AnimationClip idle = FindClip(otherFbx, "idle");
        AnimationClip run = FindClip(otherFbx, "run");
        AnimationClip set = FindClip(otherFbx, "set") ?? FindClip(otherFbx, "volley") ?? FindClip(otherFbx, "overhead") ?? FindClip(otherFbx, "jump");
        if (idle == null)
        {
            EditorUtility.DisplayDialog("VolleyVision", "No idle animation found. Put an FBX with \"idle\" in its file name in the same folder.", "OK");
            return;
        }

        EnsureFolder(PrefabDir);
        var controller = BuildController($"{PrefabDir}/Setter.controller", idle, run, set);
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);

        // Setter prefab
        var setter = new GameObject("Setter");
        var setterModel = AddModel(setter.transform, model, controller);
        var release = new GameObject("ReleasePoint").transform;
        release.SetParent(setter.transform, false);
        release.localPosition = ReleasePointLocal;
        var sa = setter.AddComponent<SetterAnimator>();
        var so = new SerializedObject(sa);
        so.FindProperty("animator").objectReferenceValue = setterModel.GetComponent<Animator>();
        so.FindProperty("releasePoint").objectReferenceValue = release;
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(setter, $"{PrefabDir}/Setter.prefab");
        Object.DestroyImmediate(setter);

        var opp = new GameObject("Opponent");
        AddModel(opp.transform, model, controller);
        var cap = opp.AddComponent<CapsuleCollider>();
        cap.height = 1.8f;
        cap.radius = 0.25f;
        cap.center = new Vector3(0f, 0.9f, 0f);
        PrefabUtility.SaveAsPrefabAsset(opp, $"{PrefabDir}/Opponent.prefab");
        Object.DestroyImmediate(opp);

        AssetDatabase.SaveAssets();
        string missing = (run == null ? " No run clip found (setter will slide while idle)." : "")
                       + (set == null ? " No set/jump clip found (Set trigger does nothing yet)." : "");
        EditorUtility.DisplayDialog("VolleyVision",
            $"Made Setter.prefab, Opponent.prefab and Setter.controller in {PrefabDir}." + missing, "OK");
        Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/Setter.prefab");
    }

    static AnimatorController BuildController(string path, AnimationClip idle, AnimationClip run, AnimationClip set)
    {
        AssetDatabase.DeleteAsset(path);
        var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
        ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
        ac.AddParameter("Set", AnimatorControllerParameterType.Trigger);

        var sm = ac.layers[0].stateMachine;
        var loco = ac.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
        tree.blendType = BlendTreeType.Simple1D;
        tree.blendParameter = "Speed";
        tree.useAutomaticThresholds = false;
        tree.AddChild(idle, 0f);
        if (run != null) tree.AddChild(run, RunSpeed);
        sm.defaultState = loco;

        var setState = sm.AddState("Set");
        setState.motion = set != null ? set : idle;
        var toSet = sm.AddAnyStateTransition(setState);
        toSet.AddCondition(AnimatorConditionMode.If, 0f, "Set");
        toSet.hasExitTime = false;
        toSet.duration = 0.1f;
        toSet.canTransitionToSelf = false;
        var back = setState.AddTransition(loco);
        back.hasExitTime = true;
        back.exitTime = 0.9f;
        back.duration = 0.2f;

        AssetDatabase.SaveAssets();
        return ac;
    }

    static GameObject AddModel(Transform parent, GameObject model, RuntimeAnimatorController controller)
    {
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
        inst.transform.SetParent(parent, false);
        inst.name = "Model";
        var anim = inst.GetComponent<Animator>();
        if (anim == null) anim = inst.AddComponent<Animator>();
        anim.runtimeAnimatorController = controller;
        anim.applyRootMotion = false;
        return inst;
    }

    static AnimationClip FindClip(string[] paths, string keyword)
    {
        foreach (var p in paths.Where(p => Has(p, keyword)))
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip != null) return clip;
        }
        return null;
    }

    static bool Has(string path, string keyword) =>
        Path.GetFileNameWithoutExtension(path).ToLower().Contains(keyword);

    [MenuItem("Tools/VolleyVision/2. Place Opponents In Open Scene")]
    static void PlaceOpponents()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/Opponent.prefab");
        if (prefab == null)
        {
            EditorUtility.DisplayDialog("VolleyVision", "Run step 1 first (no Opponent.prefab yet).", "OK");
            return;
        }
        var existing = GameObject.Find("Opponents");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        var root = new GameObject("Opponents");
        Undo.RegisterCreatedObjectUndo(root, "Place Opponents");
        foreach (var spot in OpponentSpots)
        {
            var o = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
            o.name = spot.name;
            o.transform.SetPositionAndRotation(spot.pos, Quaternion.Euler(0f, 180f, 0f)); // face the player (south)
        }
        EditorSceneManager.MarkSceneDirty(root.scene);
        Selection.activeGameObject = root;
    }

    [MenuItem("Tools/VolleyVision/3. Set Up Player (Jump + Reset + Start Mark)")]
    static void SetUpPlayer()
    {
        var origin = Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
        if (origin == null)
        {
            EditorUtility.DisplayDialog("VolleyVision", "No XR Origin in the open scene.", "OK");
            return;
        }

        var mark = GameObject.Find("ApproachStartMark");
        if (mark == null)
        {
            mark = new GameObject("ApproachStartMark");
            Undo.RegisterCreatedObjectUndo(mark, "Start Mark");
            mark.transform.SetPositionAndRotation(StartMarkPos, Quaternion.identity); // +Z faces the net

            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "Disc";
            Object.DestroyImmediate(disc.GetComponent<Collider>());
            disc.transform.SetParent(mark.transform, false);
            disc.transform.localScale = new Vector3(0.5f, 0.005f, 0.5f);
            disc.transform.localPosition = new Vector3(0f, 0.005f, 0f);

            var arrow = GameObject.CreatePrimitive(PrimitiveType.Cube);
            arrow.name = "Arrow";
            Object.DestroyImmediate(arrow.GetComponent<Collider>());
            arrow.transform.SetParent(mark.transform, false);
            arrow.transform.localScale = new Vector3(0.08f, 0.01f, 0.4f);
            arrow.transform.localPosition = new Vector3(0f, 0.012f, 0.25f);

            const string matPath = "Assets/Materials/StartMark.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                mat = new Material(shader);
                mat.SetColor("_BaseColor", new Color(1f, 0.75f, 0.1f));
                mat.color = new Color(1f, 0.75f, 0.1f);
                EnsureFolder("Assets/Materials");
                AssetDatabase.CreateAsset(mat, matPath);
            }
            disc.GetComponent<Renderer>().sharedMaterial = mat;
            arrow.GetComponent<Renderer>().sharedMaterial = mat;
        }

        var go = origin.gameObject;
        if (go.GetComponent<SwingJump>() == null) Undo.AddComponent<SwingJump>(go);
        var reset = go.GetComponent<RallyResetter>();
        if (reset == null) reset = Undo.AddComponent<RallyResetter>(go);
        var so = new SerializedObject(reset);
        so.FindProperty("startMark").objectReferenceValue = mark.transform;
        so.ApplyModifiedProperties();

        EditorSceneManager.MarkSceneDirty(go.scene);
        Selection.activeGameObject = go;
    }

    [MenuItem("Tools/VolleyVision/4. Add Feedback Object")]
    static void AddFeedback()
    {
        if (Object.FindFirstObjectByType<RallyFeedback>() != null)
        {
            EditorUtility.DisplayDialog("VolleyVision", "There's already a RallyFeedback in this scene.", "OK");
            return;
        }
        var go = new GameObject("Feedback");
        Undo.RegisterCreatedObjectUndo(go, "Feedback");
        go.AddComponent<RallyFeedback>();
        go.AddComponent<FeedbackTester>();
        EditorSceneManager.MarkSceneDirty(go.scene);
        Selection.activeGameObject = go;
    }

    static void EnsureFolder(string path)
    {
        var parts = path.Split('/');
        var current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            var next = $"{current}/{parts[i]}";
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
#endif
