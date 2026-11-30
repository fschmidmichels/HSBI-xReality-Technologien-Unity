using System.Collections.Generic;
using System.Linq;
using System.Text;
using Meta.XR.MRUtilityKit;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Baut aus BowlingVR die Mixed-Reality-Szene BowlingMR.
public static class MRSetup
{
    const string VrScene = "Assets/Scenes/BowlingVR.unity";
    const string MrScene = "Assets/Scenes/BowlingMR.unity";

    public static string Run()
    {
        var log = new StringBuilder();

        // 1. Szene kopieren und öffnen
        if (EditorSceneManager.GetActiveScene().isDirty && EditorSceneManager.GetActiveScene().path != MrScene)
            return "Abbruch: aktive Szene hat ungespeicherte Änderungen.";
        if (!System.IO.File.Exists(MrScene))
        {
            if (!AssetDatabase.CopyAsset(VrScene, MrScene)) return "CopyAsset fehlgeschlagen";
            log.AppendLine("Szene kopiert");
        }
        var scene = EditorSceneManager.OpenScene(MrScene, OpenSceneMode.Single);

        // 2. Gebackenes Licht der VR-Halle entfernen
        Lightmapping.lightingDataAsset = null;
        var ls = Lightmapping.lightingSettings;
        if (ls != null) log.AppendLine("LightingSettings: " + ls.name + " (bleibt, wird nicht neu gebacken)");

        // 3. Unnötiges entfernen
        foreach (var name in new[] { "BowlingHall", "Teleport NavMesh", "Teleport Physics Blocker", "TestBall", "Global Volume", "[BuildingBlock] Spatial Audio" })
        {
            var go = GameObject.Find(name) ?? FindInactiveRoot(scene, name);
            if (go != null) { Object.DestroyImmediate(go); log.AppendLine("entfernt: " + name); }
        }

        var lane = GameObject.Find("BowlingLane");
        if (PrefabUtility.IsPartOfPrefabInstance(lane))
        {
            PrefabUtility.UnpackPrefabInstance(lane, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            log.AppendLine("BowlingLane entpackt");
        }
        var hall = lane.transform.Find("Hall");
        if (hall != null) { Object.DestroyImmediate(hall.gameObject); log.AppendLine("entfernt: BowlingLane/Hall"); }

        // 4. Camera Rig: Ursprung, kein Teleport/Drehen (würde Passthrough und echte Welt gegeneinander verschieben)
        var rig = GameObject.Find("[BuildingBlock] Camera Rig");
        rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var navMod = rig.GetComponent("NavMeshModifier");
        if (navMod != null) Object.DestroyImmediate(navMod);
        var locomotor = rig.transform.Find("[BuildingBlock] OVRComprehensiveInteractionRig/Locomotor");
        if (locomotor != null) { locomotor.gameObject.SetActive(false); log.AppendLine("Locomotor deaktiviert"); }

        // 5. Passthrough
        var ovrManager = rig.GetComponent<OVRManager>();
        ovrManager.isInsightPassthroughEnabled = true;
        var so = new SerializedObject(ovrManager);
        var p = so.FindProperty("requestScenePermissionOnStartup");
        if (p != null) { p.boolValue = true; log.AppendLine("Scene-Permission beim Start anfragen: an"); }
        else log.AppendLine("WARN: requestScenePermissionOnStartup nicht gefunden");
        so.ApplyModifiedPropertiesWithoutUndo();

        var pt = GameObject.Find("[MR] Passthrough");
        if (pt == null)
        {
            pt = new GameObject("[MR] Passthrough");
            pt.AddComponent<OVRPassthroughLayer>();
        }
        foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
        }

        // 6. Licht: nur noch das Directional Light, echtzeit, für Schatten von Kugel und Pins
        var light = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var l in light)
        {
            if (l.type == LightType.Directional)
            {
                l.lightmapBakeType = LightmapBakeType.Realtime;
                l.shadows = LightShadows.Soft;
                l.gameObject.name = "ShadowLight (Directional)";
                log.AppendLine("Licht: " + l.name + " Realtime");
            }
            else { log.AppendLine("WARN weiteres Licht: " + l.name); }
        }
        RenderSettings.skybox = null;

        // 7. Alles Bewegliche unter BowlingSetup (Ursprung = Mitte der Foul-Linie)
        var setup = GameObject.Find("BowlingSetup") ?? new GameObject("BowlingSetup");
        setup.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (var name in new[] { "BowlingLane", "BallRack", "BowlingBall", "ScoreBoard", "ScoreHistoryBoard", "EvaluationAudio",
                                     "RestartButton", "GameResetButton", "BumperButton", "OnboardingHint" })
        {
            var go = GameObject.Find(name);
            if (go == null) { log.AppendLine("WARN fehlt: " + name); continue; }
            go.transform.SetParent(setup.transform, true);
        }
        // Statische Flags weg: sonst Static Batching, und die Bahn ließe sich zur Laufzeit nicht verschieben
        int cleared = 0;
        foreach (var t in setup.GetComponentsInChildren<Transform>(true))
        {
            if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
            {
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                cleared++;
            }
        }
        log.AppendLine("Static-Flags entfernt: " + cleared);

        // 8. MRUK
        var mrukGo = GameObject.Find("MRUK") ?? new GameObject("MRUK");
        var mruk = GetOrAdd<MRUK>(mrukGo);
        if (mruk.SceneSettings == null) mruk.SceneSettings = new MRUK.MRUKSettings();
        mruk.SceneSettings.DataSource = MRUK.SceneDataSource.DeviceWithPrefabFallback;
        mruk.SceneSettings.LoadSceneOnStartup = true;
        mruk.EnableWorldLock = true;
        var roomGuids = AssetDatabase.FindAssets("LivingRoom00 t:Prefab");
        var rooms = roomGuids.Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)))
                             .Where(g => g != null && g.name == "LivingRoom00").Take(1).ToArray();
        mruk.SceneSettings.RoomPrefabs = rooms;
        log.AppendLine("MRUK Fallback-Raum: " + (rooms.Length > 0 ? AssetDatabase.GetAssetPath(rooms[0]) : "KEINER"));
        EditorUtility.SetDirty(mruk);

        // 9. Platzierung
        var placement = GetOrAdd<MRLanePlacement>(setup);
        placement.setupRoot = setup.transform;
        placement.laneControls = Object.FindFirstObjectByType<LaneControls>();
        var ts = rig.transform.Find("TrackingSpace");
        placement.head = ts.Find("CenterEyeAnchor");
        var rightCtrl = ts.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "RightControllerAnchor");
        placement.rayOrigin = rightCtrl != null ? rightCtrl : ts.Find("RightHandAnchor");
        log.AppendLine("Zielstrahl: " + placement.rayOrigin.name);

        // Zielstrahl
        var rayGo = FindChildOrNew(setup.transform, "PlacementRay");
        rayGo.transform.SetParent(setup.transform, false);
        var lr = GetOrAdd<LineRenderer>(rayGo);
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.widthMultiplier = 0.006f;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        var rayMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Bowling/Materials/PlacementRay.mat");
        if (rayMat == null)
        {
            rayMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            rayMat.color = new Color(0.2f, 0.9f, 1f);
            AssetDatabase.CreateAsset(rayMat, "Assets/Bowling/Materials/PlacementRay.mat");
        }
        lr.sharedMaterial = rayMat;
        lr.enabled = false;
        placement.rayLine = lr;

        // Hinweistext links vom Standplatz
        var hintGo = FindChildOrNew(setup.transform, "PlacementHint");
        hintGo.transform.SetParent(setup.transform, false);
        hintGo.transform.localPosition = new Vector3(-0.9f, 1.35f, -0.8f);
        hintGo.transform.localRotation = Quaternion.Euler(0f, -30f, 0f);
        var tmp = GetOrAdd<TextMeshPro>(hintGo);
        tmp.text = "Raum wird geladen ...";
        tmp.fontSize = 0.5f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
        tmp.outlineWidth = 0.2f;
        tmp.outlineColor = Color.black;
        tmp.rectTransform.sizeDelta = new Vector2(1.0f, 0.5f);
        placement.hintText = tmp;
        EditorUtility.SetDirty(placement);

        // 10. Speichern, Build-Liste
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        var list = EditorBuildSettings.scenes.ToList();
        if (!list.Any(s => s.path == MrScene))
        {
            list.Add(new EditorBuildSettingsScene(MrScene, true));
            EditorBuildSettings.scenes = list.ToArray();
            log.AppendLine("BowlingMR in Build-Liste ergänzt");
        }
        log.AppendLine("Build-Liste: " + string.Join(", ", EditorBuildSettings.scenes.Select(s => s.path + (s.enabled ? "" : " (aus)"))));
        return log.ToString();
    }

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c != null ? c : go.AddComponent<T>();
    }

    static GameObject FindChildOrNew(Transform parent, string name)
    {
        var t = parent.Find(name);
        return t != null ? t.gameObject : new GameObject(name);
    }

    static GameObject FindInactiveRoot(UnityEngine.SceneManagement.Scene scene, string name)
    {
        return scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);
    }
}
