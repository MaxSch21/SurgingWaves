using System;
using System.IO;
using SurgingWaves.Creature;
using SurgingWaves.FishCrane;
using SurgingWaves.Fishing;
using SurgingWaves.Interaction;
using SurgingWaves.Radar;
using SurgingWaves.Radio;
using SurgingWaves.Seagull;
using SurgingWaves.Story;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace SurgingWaves.EditorTools
{
    /// <summary>
    /// One-time setup of the story test sequence in the active scene (fishing, radio, seagull, creature,
    /// timelines). Run via Tools > Surging Waves > Setup Story Scene. Scene changes support Undo;
    /// created assets (timelines, placeholder audio) are not undone. This script can be deleted afterwards.
    /// </summary>
    public static class StorySceneSetup
    {
        private const string TimelineFolder = "Assets/Timelines";
        private const string SignalFolder = "Assets/Timelines/Signals";
        private const string AudioFolder = "Assets/Audio/Placeholder";
        private const string FishPrefabPath = "Assets/Prefabs/Fish/FlexibleFishPrototype.prefab";
        private const string TrashPrefabPath = "Assets/Prefabs/Fish/TrashPrototype.prefab";

        [MenuItem("Tools/Surging Waves/Setup Story Scene")]
        private static void Run()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (GameObject.Find("StoryAnchors") != null)
            {
                EditorUtility.DisplayDialog("Story Setup", "Die Szene ist bereits eingerichtet ('StoryAnchors' existiert).", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Story Setup",
                    $"Story-Testablauf in der aktiven Szene '{scene.name}' einrichten?\n\n" +
                    "Die bisherigen Kinder von 'Story' werden ersetzt. Szenenänderungen lassen sich mit Strg+Z rückgängig machen.",
                    "Einrichten", "Abbrechen")) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Setup Story Scene");
            int group = Undo.GetCurrentGroup();
            try
            {
                Setup();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog("Story Setup", "Fehler beim Einrichten, siehe Konsole.\n" + e.Message, "OK");
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static void Setup()
        {
            // ---------- Find existing systems ----------
            BoatWaveMotion wave = Find<BoatWaveMotion>("BoatWaveMotion");
            Transform boat = wave.transform;
            FishCraneController crane = Find<FishCraneController>("FishCraneController");
            RadarContactManager contacts = Find<RadarContactManager>("RadarContactManager");
            RadarNavigation navigation = Find<RadarNavigation>("RadarNavigation");
            BoatControls controls = Find<BoatControls>("BoatControls");
            RadioController radio = Find<RadioController>("RadioController");
            HelmMouseControl wheel = null, lever = null;
            foreach (HelmMouseControl c in All<HelmMouseControl>())
                if (c.controlType == HelmMouseControl.ControlType.SteeringWheel) wheel = c; else lever = c;
            HingedDoor hatchLid = null, door = null;
            foreach (HingedDoor d in All<HingedDoor>())
            {
                int type = new SerializedObject(d).FindProperty("motionType").enumValueIndex;
                if (type == 1) hatchLid = d; else if (door == null) door = d;
            }
            if (hatchLid == null) throw new InvalidOperationException("Keine Bodenklappe (HingedDoor, FloorHatch) gefunden.");

            Bounds boatBounds = LocalBounds(boat);
            if (boatBounds.size.x > boatBounds.size.z * 1.2f)
                Debug.LogWarning("Story Setup: Das Boot ist entlang seiner lokalen X-Achse länger als entlang Z. " +
                                 "Bug/Heck-Punkte wurden entlang Z gesetzt, bitte prüfen.");
            float waterY = boat.position.y;
            WaterSurface[] water = Object.FindObjectsByType<WaterSurface>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            if (water.Length > 0) waterY = water[0].transform.position.y;

            // ---------- Story root ----------
            GameObject storyGo = GameObject.Find("Story");
            if (storyGo == null) storyGo = Create("Story", null);
            Transform story = storyGo.transform;
            for (int i = story.childCount - 1; i >= 0; i--)
                Undo.DestroyObjectImmediate(story.GetChild(i).gameObject);
            StoryDirector director = GetOrAdd<StoryDirector>(storyGo);
            StoryCounters counters = GetOrAdd<StoryCounters>(storyGo);
            SetRef(director, "counters", counters);

            // ---------- Fishing ----------
            RadarContactManagerHold(contacts);
            FishingCatch fishing = Object.FindFirstObjectByType<FishingCatch>(FindObjectsInactive.Include);
            if (fishing == null) fishing = Undo.AddComponent<FishingCatch>(Create("Fishing", null));
            SetRef(fishing, "crane", crane);
            SetRef(fishing, "contacts", contacts);
            SetRef(fishing, "navigation", navigation);
            SetRef(fishing, "counters", counters);
            SetRefArray(fishing, "fishPrefabs", AssetDatabase.LoadAssetAtPath<GameObject>(FishPrefabPath));
            GameObject trashPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TrashPrefabPath);
            if (trashPrefab != null) SetRefArray(fishing, "trashPrefabs", trashPrefab);
            if (new SerializedObject(fishing).FindProperty("dropPoint").objectReferenceValue == null)
            {
                Transform drop = FindChild(crane.transform, "DropPoint");
                if (drop != null) SetRef(fishing, "dropPoint", drop);
                else Debug.LogWarning("Story Setup: Kein 'DropPoint' am Kran gefunden. Bitte an FishingCatch zuweisen.");
            }

            // Hatch trigger below the closed hatch lid.
            Bounds lid = WorldBounds(hatchLid.transform);
            Transform hatchParent = hatchLid.transform.parent != null ? hatchLid.transform.parent : boat;
            GameObject hatchGo = Create("FishHatchTrigger", hatchParent);
            hatchGo.transform.position = lid.center - boat.up * 0.4f;
            hatchGo.transform.rotation = boat.rotation;
            BoxCollider hatchBox = hatchGo.AddComponent<BoxCollider>();
            hatchBox.isTrigger = true;
            hatchBox.size = Divide(new Vector3(Mathf.Max(0.3f, lid.size.x * 0.9f), 0.5f, Mathf.Max(0.3f, lid.size.z * 0.9f)),
                hatchGo.transform.lossyScale);
            FishHatch hatch = hatchGo.AddComponent<FishHatch>();
            SetRef(hatch, "counters", counters);

            // ---------- Radio ----------
            AudioClip noiseClip = WriteWav("RadioNoise_Placeholder.wav", 2f, NoiseSample);
            AudioClip newsClip = WriteWav("News_Trash_Placeholder.wav", 8f, NewsSample);
            var radioSo = new SerializedObject(radio);
            AudioSource stationAudio = radioSo.FindProperty("stationAudio").objectReferenceValue as AudioSource;
            int stationCount = Mathf.Min(5, radioSo.FindProperty("stations").arraySize);
            int newsStation = Mathf.Max(0, stationCount - 1);
            if (radioSo.FindProperty("noiseAudio").objectReferenceValue == null)
            {
                GameObject noiseGo = Create("NoiseAudio", radio.transform);
                AudioSource noise = noiseGo.AddComponent<AudioSource>();
                noise.playOnAwake = false;
                noise.loop = true;
                noise.volume = 0.5f;
                if (stationAudio != null)
                {
                    noise.spatialBlend = stationAudio.spatialBlend;
                    noise.minDistance = stationAudio.minDistance;
                    noise.maxDistance = stationAudio.maxDistance;
                    noise.rolloffMode = stationAudio.rolloffMode;
                    noise.outputAudioMixerGroup = stationAudio.outputAudioMixerGroup;
                }
                SetRef(radio, "noiseAudio", noise);
            }
            if (radioSo.FindProperty("noiseClip").objectReferenceValue == null) SetRef(radio, "noiseClip", noiseClip);

            // ---------- Boat shake ----------
            BoatShake shake = GetOrAdd<BoatShake>(boat.gameObject);

            // ---------- Seagull ----------
            Transform perchBow = CreatePoint("Perch_Bow", boat, SurfacePoint(boat, boatBounds, boatBounds.center.x, boatBounds.center.z + boatBounds.extents.z * 0.8f));
            Transform perchRoof = CreatePoint("Perch_Roof", boat, SurfacePoint(boat, boatBounds, boatBounds.center.x, boatBounds.center.z));
            Transform perchStern = CreatePoint("Perch_Stern", boat, SurfacePoint(boat, boatBounds, boatBounds.center.x, boatBounds.center.z - boatBounds.extents.z * 0.8f));
            Transform stealPoint = CreatePoint("Seagull_StealPoint", boat, lid.center + boat.up * (lid.extents.y + 0.05f));
            Transform spawnPoint = CreatePoint("Seagull_SpawnPoint", null,
                boat.position - boat.forward * 60f + boat.right * 30f + Vector3.up * 25f);

            Collider stealZone = null;
            if (door != null)
            {
                GameObject zoneGo = Create("Seagull_StealZone_CabinExit", boat);
                zoneGo.transform.SetPositionAndRotation(WorldBounds(door.transform).center, boat.rotation);
                BoxCollider zone = zoneGo.AddComponent<BoxCollider>();
                zone.isTrigger = true;
                zone.size = Divide(new Vector3(2.2f, 2.5f, 2.2f), zoneGo.transform.lossyScale);
                stealZone = zone;
            }

            GameObject gullGo = Create("Seagull", null);
            gullGo.transform.position = spawnPoint.position;
            GameObject gullVisual = Primitive(PrimitiveType.Sphere, "Visual", gullGo.transform, new Vector3(0.35f, 0.25f, 0.55f));
            GameObject beakFish = Primitive(PrimitiveType.Capsule, "FishInBeak", gullVisual.transform, new Vector3(0.15f, 0.4f, 0.15f));
            beakFish.transform.localPosition = new Vector3(0f, -0.1f, 0.6f);
            beakFish.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            SeagullController gull = gullGo.AddComponent<SeagullController>();
            SetRef(gull, "boatCenter", boat);
            SetRef(gull, "visual", gullVisual);
            SetRef(gull, "spawnPoint", spawnPoint);
            SetRefArray(gull, "perches", perchBow, perchRoof, perchStern);
            SetRef(gull, "hatch", hatch);
            SetRef(gull, "stealPoint", stealPoint);
            SetRef(gull, "fishInBeak", beakFish);
            SetRef(gull, "counters", counters);
            if (stealZone != null) SetRef(gull, "stealTriggerZone", stealZone);

            // ---------- Creature anchors ----------
            GameObject anchors = Create("StoryAnchors", null);
            anchors.transform.SetPositionAndRotation(new Vector3(boat.position.x, waterY, boat.position.z),
                Quaternion.Euler(0f, boat.eulerAngles.y, 0f));

            Transform horizonAnchor = Create("Anchor_Horizon", anchors.transform).transform;
            horizonAnchor.localPosition = new Vector3(0f, 0f, 160f);
            horizonAnchor.localRotation = Quaternion.Euler(0f, 180f, 0f);
            CreatureController horizonCreature = CreateCreature("Creature_Horizon", horizonAnchor,
                new Vector3(12f, 30f, 12f), Quaternion.identity, new Vector3(0f, -40f, 0f));

            Transform underAnchor = Create("Anchor_UnderBoat", anchors.transform).transform;
            underAnchor.localPosition = new Vector3(0f, -12f, 0f);
            underAnchor.localRotation = Quaternion.Euler(0f, 90f, 0f);
            CreatureController underCreature = CreateCreature("Creature_UnderBoat", underAnchor,
                new Vector3(8f, 18f, 8f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0f, 0f, -60f));

            // ---------- Timelines ----------
            EnsureFolder(TimelineFolder);
            EnsureFolder(SignalFolder);
            SignalAsset sigShow = Signal("SIG_CreatureShow");
            SignalAsset sigHide = Signal("SIG_CreatureHide");
            SignalAsset sigStatic = Signal("SIG_RadioStatic");
            SignalAsset sigRumbleOn = Signal("SIG_RumbleStart");
            SignalAsset sigRumbleOff = Signal("SIG_RumbleStop");
            SignalAsset sigImpact = Signal("SIG_ImpactSteeringBroken");

            PlayableDirector horizonDirector = CreateTimeline("TL_Horizon", horizonCreature, 12f,
                new[] { 0f, 4f, 8f, 12f }, new[] { -40f, 5f, 5f, -40f }, null,
                out SignalTrack horizonSignals, out SignalReceiver horizonReceiver);
            Emit(horizonSignals, 0.1, sigShow);
            Emit(horizonSignals, 5.0, sigStatic);
            Emit(horizonSignals, 11.9, sigHide);
            React(horizonReceiver, sigShow, e => UnityEventTools.AddPersistentListener(e, horizonCreature.Show));
            React(horizonReceiver, sigHide, e => UnityEventTools.AddPersistentListener(e, horizonCreature.Hide));
            React(horizonReceiver, sigStatic, e => UnityEventTools.AddFloatPersistentListener(e, radio.Interference, 1.5f));

            PlayableDirector underDirector = CreateTimeline("TL_UnderBoat", underCreature, 14f,
                new[] { 0f, 14f }, new[] { -60f, 60f }, "z",
                out SignalTrack underSignals, out SignalReceiver underReceiver);
            Emit(underSignals, 0.1, sigShow);
            Emit(underSignals, 2.0, sigStatic);
            Emit(underSignals, 3.0, sigRumbleOn);
            Emit(underSignals, 6.5, sigImpact);
            Emit(underSignals, 10.0, sigRumbleOff);
            Emit(underSignals, 13.9, sigHide);
            React(underReceiver, sigShow, e => UnityEventTools.AddPersistentListener(e, underCreature.Show));
            React(underReceiver, sigHide, e => UnityEventTools.AddPersistentListener(e, underCreature.Hide));
            React(underReceiver, sigStatic, e => UnityEventTools.AddFloatPersistentListener(e, radio.Interference, 8f));
            React(underReceiver, sigRumbleOn, e => UnityEventTools.AddFloatPersistentListener(e, shake.SetContinuousShake, 0.3f));
            React(underReceiver, sigRumbleOff, e => UnityEventTools.AddFloatPersistentListener(e, shake.SetContinuousShake, 0f));
            React(underReceiver, sigImpact, e =>
            {
                UnityEventTools.AddFloatPersistentListener(e, shake.Shake, 1.5f);
                if (wheel != null)
                {
                    AddEnabled(e, wheel, false);
                    HelmVRControl wheelVr = wheel.GetComponent<HelmVRControl>();
                    if (wheelVr != null) AddEnabled(e, wheelVr, false);
                }
                UnityEventTools.AddFloatPersistentListener(e, controls.SetSteering, 0.4f);
            });

            // ---------- Story steps ----------
            var s01 = Step<WaitForCounterStep>(story, "01 Task - 3 Fische abliefern", "Fische in die Luke bringen.");
            SetString(s01, "counterName", "fishDeposited"); SetInt(s01, "value", 3);

            var s02 = Step<EventStep>(story, "02 Happening - Moewe kommt", "Möwe erscheint und kreist.");
            UnityEventTools.AddPersistentListener(s02.onBegin, gull.Arrive);

            var s03 = Step<WaitForCounterStep>(story, "03 Task - erster Muell im Netz", "Weiterfischen, bis Müll im Netz ist.");
            SetString(s03, "counterName", "trashCaught"); SetInt(s03, "value", 1);

            var s04 = Step<EventStep>(story, "04 Happening - Radio Muell-Nachricht", "Rauschen, dann wechselt das Radio auf den Nachrichtensender.");
            RadioBroadcast news = s04.gameObject.AddComponent<RadioBroadcast>();
            SetRef(news, "radio", radio);
            SetInt(news, "station", newsStation);
            SetRef(news, "clip", newsClip);
            SetString(news, "info", "NACHRICHTEN: Immer mehr Müll im Meer");
            UnityEventTools.AddPersistentListener(s04.onBegin, news.Force);

            var s05 = Step<WaitForCounterStep>(story, "05 Task - 5 weitere Fische", "Weitere Fische abliefern (Möwe stiehlt nebenbei).");
            SetString(s05, "counterName", "fishDeposited"); SetInt(s05, "value", 5); SetBool(s05, "relativeToStepStart", true);

            var s06 = Step<EventStep>(story, "06 Happening - Moewe an den Bug, Motor aus", "Möwe setzt sich an den Bug, Boot stoppt, Gashebel gesperrt.");
            UnityEventTools.AddObjectPersistentListener<Transform>(s06.onBegin, gull.FlyTo, perchBow);
            UnityEventTools.AddBoolPersistentListener(s06.onBegin, gull.SetScareable, false);
            UnityEventTools.AddIntPersistentListener(s06.onBegin, controls.SetThrottleStep, 0);
            AddLeverEnabled(s06.onBegin, lever, false);

            var s07 = Step<WaitForLookStep>(story, "07 Task - zur Moewe am Bug schauen", "Spieler schaut zur Möwe; Fallback nach 90 s.");
            SetRef(s07, "target", perchBow); SetFloat(s07, "maxAngle", 25f); SetFloat(s07, "holdTime", 1f);
            SetFloat(s07, "timeout", 90f);

            var s08 = Step<TimelineStep>(story, "08 Happening - Creature am Horizont", "Creature taucht hinter der Möwe am Horizont auf.");
            SetRef(s08, "timeline", horizonDirector);

            var s09 = Step<EventStep>(story, "09 Happening - Moewe frei, Motor wieder an", "Möwe normal, Gashebel wieder frei.");
            UnityEventTools.AddPersistentListener(s09.onBegin, gull.Release);
            UnityEventTools.AddBoolPersistentListener(s09.onBegin, gull.SetScareable, true);
            AddLeverEnabled(s09.onBegin, lever, true);

            var s10 = Step<WaitForSecondsStep>(story, "10 Task - Pause", "Spieler fischt weiter.");
            SetFloat(s10, "seconds", 45f);

            var s11 = Step<EventStep>(story, "11 Happening - Motor aus", "Boot stoppt, Gashebel gesperrt.");
            UnityEventTools.AddIntPersistentListener(s11.onBegin, controls.SetThrottleStep, 0);
            AddLeverEnabled(s11.onBegin, lever, false);

            var s12 = Step<TimelineStep>(story, "12 Happening - Creature unter dem Boot", "Rauschen, Rumpeln, Stoß, Lenkung defekt.");
            SetRef(s12, "timeline", underDirector);

            var s13 = Step<EventStep>(story, "13 Happening - Moewe fliegt weg (Finale folgt)", "Platzhalter bis Paket 6.");
            UnityEventTools.AddPersistentListener(s13.onBegin, gull.Leave);

            Selection.activeGameObject = storyGo;
            Debug.Log("Story Setup abgeschlossen. Szene speichern (Strg+S). Positionen von Sitzplätzen, Luken-Trigger und Ankern bitte prüfen.");
        }

        // ---------- Scene helpers ----------

        private static T Find<T>(string label) where T : Object
        {
            T found = Object.FindFirstObjectByType<T>(FindObjectsInactive.Include);
            if (found == null) throw new InvalidOperationException($"Kein {label} in der Szene gefunden.");
            return found;
        }

        private static T GetOrAdd<T>(GameObject go) where T : Component =>
            go.TryGetComponent(out T existing) ? existing : Undo.AddComponent<T>(go);

        private static T[] All<T>() where T : Object =>
            Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        private static GameObject Create(string name, Transform parent)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            if (parent != null) go.transform.SetParent(parent, false);
            return go;
        }

        private static Transform CreatePoint(string name, Transform parent, Vector3 worldPosition)
        {
            Transform t = Create(name, parent).transform;
            t.position = worldPosition;
            return t;
        }

        private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 scale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localScale = scale;
            return go;
        }

        private static CreatureController CreateCreature(string name, Transform anchor, Vector3 visualScale,
            Quaternion visualRotation, Vector3 startLocalPosition)
        {
            GameObject root = Create(name, anchor);
            root.transform.localPosition = startLocalPosition;
            root.AddComponent<Animator>();
            GameObject visual = Primitive(PrimitiveType.Capsule, "Visual", root.transform, visualScale);
            visual.transform.localRotation = visualRotation;
            CreatureController creature = root.AddComponent<CreatureController>();
            SetRef(creature, "visual", visual);
            return creature;
        }

        private static Transform FindChild(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void RadarContactManagerHold(RadarContactManager contacts) => SetBool(contacts, "holdReachedFish", true);

        private static Bounds WorldBounds(Transform root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds(root.position, Vector3.one * 0.5f);
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        /// <summary>Renderer bounds in the root's local space (ignores rig/camera renderers).</summary>
        private static Bounds LocalBounds(Transform root)
        {
            bool has = false;
            Bounds local = default;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r.GetComponentInParent<Camera>(true) != null) continue;
                Bounds w = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = w.center + Vector3.Scale(w.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = root.InverseTransformPoint(corner);
                    if (!has) { local = new Bounds(p, Vector3.zero); has = true; }
                    else local.Encapsulate(p);
                }
            }
            return has ? local : new Bounds(Vector3.zero, Vector3.one);
        }

        /// <summary>Highest boat collider surface below the given local X/Z position.</summary>
        private static Vector3 SurfacePoint(Transform boat, Bounds local, float x, float z)
        {
            Physics.SyncTransforms();
            Vector3 top = boat.TransformPoint(new Vector3(x, local.max.y + 1f, z));
            float distance = Vector3.Distance(top, boat.TransformPoint(new Vector3(x, local.min.y, z))) + 1f;
            RaycastHit[] hits = Physics.RaycastAll(top, Vector3.down, distance, ~0, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (RaycastHit hit in hits)
                if (hit.collider.transform.IsChildOf(boat)) return hit.point + Vector3.up * 0.02f;
            return boat.TransformPoint(new Vector3(x, local.max.y, z));
        }

        private static Vector3 Divide(Vector3 a, Vector3 b) =>
            new Vector3(a.x / Mathf.Max(0.0001f, Mathf.Abs(b.x)), a.y / Mathf.Max(0.0001f, Mathf.Abs(b.y)), a.z / Mathf.Max(0.0001f, Mathf.Abs(b.z)));

        private static T Step<T>(Transform story, string name, string note) where T : StoryStep
        {
            GameObject go = Create(name, story);
            T step = go.AddComponent<T>();
            SetString(step, "note", note);
            return step;
        }

        private static void AddEnabled(UnityEventBase e, Behaviour behaviour, bool value)
        {
            var setter = (UnityAction<bool>)Delegate.CreateDelegate(typeof(UnityAction<bool>), behaviour,
                typeof(Behaviour).GetProperty(nameof(Behaviour.enabled)).GetSetMethod());
            UnityEventTools.AddBoolPersistentListener(e, setter, value);
        }

        private static void AddLeverEnabled(UnityEventBase e, HelmMouseControl lever, bool value)
        {
            if (lever == null) return;
            AddEnabled(e, lever, value);
            HelmVRControl vr = lever.GetComponent<HelmVRControl>();
            if (vr != null) AddEnabled(e, vr, value);
        }

        // ---------- SerializedObject helpers ----------

        private static SerializedProperty Prop(SerializedObject so, string field)
        {
            SerializedProperty p = so.FindProperty(field);
            if (p == null) throw new InvalidOperationException($"Feld '{field}' an {so.targetObject.GetType().Name} nicht gefunden.");
            return p;
        }

        private static void SetRef(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            Prop(so, field).objectReferenceValue = value;
            so.ApplyModifiedProperties();
        }

        private static void SetRefArray(Object target, string field, params Object[] values)
        {
            var so = new SerializedObject(target);
            SerializedProperty p = Prop(so, field);
            p.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedProperties();
        }

        private static void SetFloat(Object target, string field, float value)
        {
            var so = new SerializedObject(target);
            Prop(so, field).floatValue = value;
            so.ApplyModifiedProperties();
        }

        private static void SetInt(Object target, string field, int value)
        {
            var so = new SerializedObject(target);
            Prop(so, field).intValue = value;
            so.ApplyModifiedProperties();
        }

        private static void SetBool(Object target, string field, bool value)
        {
            var so = new SerializedObject(target);
            Prop(so, field).boolValue = value;
            so.ApplyModifiedProperties();
        }

        private static void SetString(Object target, string field, string value)
        {
            var so = new SerializedObject(target);
            Prop(so, field).stringValue = value;
            so.ApplyModifiedProperties();
        }

        // ---------- Timeline helpers ----------

        private static PlayableDirector CreateTimeline(string name, CreatureController creature, float duration,
            float[] times, float[] values, string animatedAxis, out SignalTrack signals, out SignalReceiver receiver)
        {
            string path = AssetDatabase.GenerateUniqueAssetPath($"{TimelineFolder}/{name}.playable");
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, path);

            // Path clip: animates the creature's local position below its anchor.
            var clip = new AnimationClip { name = name + "_Path" };
            Vector3 start = creature.transform.localPosition;
            bool alongZ = animatedAxis == "z";
            var animated = new AnimationCurve();
            for (int i = 0; i < times.Length; i++) animated.AddKey(times[i], values[i]);
            clip.SetCurve("", typeof(Transform), "m_LocalPosition.x", AnimationCurve.Constant(0f, duration, start.x));
            clip.SetCurve("", typeof(Transform), "m_LocalPosition.y", alongZ ? AnimationCurve.Constant(0f, duration, start.y) : animated);
            clip.SetCurve("", typeof(Transform), "m_LocalPosition.z", alongZ ? animated : AnimationCurve.Constant(0f, duration, start.z));
            AssetDatabase.AddObjectToAsset(clip, timeline);

            var pathTrack = timeline.CreateTrack<AnimationTrack>(null, "Creature Path");
            pathTrack.trackOffset = TrackOffset.ApplyTransformOffsets;
            pathTrack.position = Vector3.zero;
            pathTrack.rotation = Quaternion.identity;
            pathTrack.CreateClip(clip);
            signals = timeline.CreateTrack<SignalTrack>(null, "Signals");
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();

            GameObject go = Create(name, creature.transform.parent != null ? creature.transform.parent.parent : null);
            PlayableDirector director = go.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.extrapolationMode = DirectorWrapMode.None;
            receiver = go.AddComponent<SignalReceiver>();
            director.SetGenericBinding(pathTrack, creature.GetComponent<Animator>());
            director.SetGenericBinding(signals, receiver);
            return director;
        }

        private static SignalAsset Signal(string name)
        {
            string path = $"{SignalFolder}/{name}.signal";
            SignalAsset existing = AssetDatabase.LoadAssetAtPath<SignalAsset>(path);
            if (existing != null) return existing;
            var signal = ScriptableObject.CreateInstance<SignalAsset>();
            AssetDatabase.CreateAsset(signal, path);
            return signal;
        }

        private static void Emit(SignalTrack track, double time, SignalAsset signal)
        {
            var emitter = track.CreateMarker<SignalEmitter>(time);
            emitter.asset = signal;
            emitter.emitOnce = true;
            emitter.retroactive = false;
            EditorUtility.SetDirty(track);
        }

        private static void React(SignalReceiver receiver, SignalAsset signal, Action<UnityEvent> addListeners)
        {
            var reaction = new UnityEvent();
            addListeners(reaction);
            receiver.AddReaction(signal, reaction);
            EditorUtility.SetDirty(receiver);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // ---------- Placeholder audio ----------

        private static AudioClip WriteWav(string fileName, float seconds, Func<int, int, float> sample)
        {
            EnsureFolder(AudioFolder);
            string assetPath = $"{AudioFolder}/{fileName}";
            AudioClip existing = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (existing != null) return existing;

            const int rate = 44100;
            int count = Mathf.RoundToInt(seconds * rate);
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            using (var writer = new BinaryWriter(File.Create(fullPath)))
            {
                writer.Write(new[] { 'R', 'I', 'F', 'F' });
                writer.Write(36 + count * 2);
                writer.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(rate);
                writer.Write(rate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write(new[] { 'd', 'a', 't', 'a' });
                writer.Write(count * 2);
                for (int i = 0; i < count; i++)
                    writer.Write((short)(Mathf.Clamp(sample(i, rate), -1f, 1f) * short.MaxValue));
            }
            AssetDatabase.ImportAsset(assetPath);
            return AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
        }

        private static readonly System.Random NoiseRandom = new System.Random(7);
        private static float lastNoise;

        private static float NoiseSample(int i, int rate)
        {
            float white = (float)NoiseRandom.NextDouble() * 2f - 1f;
            lastNoise = Mathf.Lerp(lastNoise, white, 0.35f);
            return lastNoise * 0.6f;
        }

        private static float NewsSample(int i, int rate)
        {
            // Placeholder "news jingle": short beep pattern, repeated.
            float t = (float)i / rate;
            float cycle = t % 2f;
            bool on = cycle < 0.25f || (cycle > 0.4f && cycle < 0.65f) || (cycle > 0.8f && cycle < 1.3f);
            return on ? Mathf.Sin(2f * Mathf.PI * (cycle > 0.8f ? 440f : 660f) * t) * 0.3f : 0f;
        }
    }
}
