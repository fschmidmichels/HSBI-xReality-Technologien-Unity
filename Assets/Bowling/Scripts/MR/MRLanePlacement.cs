using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using Oculus.Interaction;
using TMPro;
using UnityEngine;

// Platziert die Bowlingbahn in einem vorher mit der Meta Quest gescannten Raum (Mixed Reality).
//
// Ablauf:
// 1. MRUK lädt den Raum (Boden, Wände, Möbel) aus dem Space Setup der Quest.
// 2. Automatische Platzierung: Der Spieler bleibt stehen, wo er ist. Die Bahn zeigt in die Richtung,
//    in der im Raum am meisten Platz ist (längster Strahl bis zur nächsten Wand oder zum nächsten Möbel).
//    Die Foul-Linie liegt approachDistance Meter vor dem Spieler auf dem echten Boden.
// 3. Manuelle Platzierung (B-Taste): Mit dem rechten Controller auf den Boden zielen. Die Foul-Linie folgt
//    dem Zielpunkt, die Bahn zeigt vom Spieler weg. Rechter Thumbstick dreht, A-Taste bestätigt.
//    Ein zweites Drücken von B platziert wieder automatisch.
//
// Die Bahn ist 1:1 so lang wie eine echte Bahn (ca. 20 m) und ragt deshalb durch die Wände des Raums.
// Neu platzieren startet ein neues Spiel (Score und Frame-Liste werden gelöscht).
public class MRLanePlacement : MonoBehaviour
{
    public enum PlacementState
    {
        WaitingForRoom,
        Placing,
        Placed
    }

    [Header("Verknüpfungen")]
    [Tooltip("Wurzelobjekt mit Bahn, Ablage, Kugel und Anzeigen. Lokaler Ursprung = Mitte der Foul-Linie, die Bahn läuft in +z.")]
    public Transform setupRoot;

    [Tooltip("Ausgangspunkt des Zielstrahls, z. B. RightControllerAnchor.")]
    public Transform rayOrigin;

    [Tooltip("Kopf des Spielers (CenterEyeAnchor).")]
    public Transform head;

    [Tooltip("LaneControls der Bahn (kennt Kugel und PinGroup).")]
    public LaneControls laneControls;

    [Tooltip("Hinweistext für die Bedienung (optional).")]
    public TMP_Text hintText;

    [Tooltip("Sichtbarer Zielstrahl während der Platzierung (optional).")]
    public LineRenderer rayLine;

    [Header("Platzierung")]
    [Tooltip("Nach dem Laden des Raums automatisch platzieren. Aus = direkt mit der manuellen Platzierung beginnen.")]
    public bool autoPlaceOnRoomLoaded = true;

    [Tooltip("Abstand in Metern vom Standplatz des Spielers bis zur Foul-Linie (wie im VR-Projekt 1,5 m).")]
    [Min(0f)]
    public float approachDistance = 1.5f;

    [Tooltip("Maximale Länge des Zielstrahls in Metern.")]
    public float maxRayDistance = 15f;

    [Tooltip("Drehgeschwindigkeit mit dem rechten Thumbstick in Grad pro Sekunde.")]
    public float rotateSpeed = 60f;

    [Tooltip("Anzahl der Richtungen, die bei der automatischen Platzierung geprüft werden.")]
    [Min(4)]
    public int autoPlaceDirections = 72;

    [Tooltip("Sekunden, die auf den Raum gewartet wird. Danach wird ohne Raumdaten platziert (Boden auf Höhe 0).")]
    public float roomTimeout = 8f;

    [Header("Sicherheitsnetz")]
    [Tooltip("Fällt die Kugel so viele Meter unter den Boden (z. B. neben dem Anlauf), kommt sie zurück auf die Ablage.")]
    public float ballLostDepth = 2f;

    [SerializeField]
    private PlacementState state = PlacementState.WaitingForRoom;

    private float floorY;
    private float yawOffset;
    private bool frozen;
    private float waitStartTime;

    private PinGroup pinGroup;
    private Rigidbody ball;
    private Rigidbody[] bodies;
    private IInteractable[] ballInteractables;

    // Startlage der Pins (lokal zu ihrem Elternobjekt) und der Kugel (lokal zu setupRoot), vor jeder Physik gemessen.
    private Transform[] pinTransforms;
    private Vector3[] pinLocalPositions;
    private Quaternion[] pinLocalRotations;
    private Vector3 ballLocalPosition;
    private Quaternion ballLocalRotation;

    public PlacementState State
    {
        get { return state; }
    }

    protected void Awake()
    {
        if (setupRoot == null)
        {
            setupRoot = transform;
        }

        if (laneControls == null)
        {
            Debug.LogError("MRLanePlacement braucht eine Referenz auf LaneControls.", this);
            enabled = false;
            return;
        }

        pinGroup = laneControls.pinGroup;
        ball = laneControls.ball;
        bodies = setupRoot.GetComponentsInChildren<Rigidbody>(true);
        ballInteractables = ball.GetComponentsInChildren<IInteractable>(true);

        Pin[] pins = pinGroup.GetComponentsInChildren<Pin>(true);
        pinTransforms = new Transform[pins.Length];
        pinLocalPositions = new Vector3[pins.Length];
        pinLocalRotations = new Quaternion[pins.Length];
        for (int index = 0; index < pins.Length; index++)
        {
            pinTransforms[index] = pins[index].transform;
            pinLocalPositions[index] = pins[index].transform.localPosition;
            pinLocalRotations[index] = pins[index].transform.localRotation;
        }

        ballLocalPosition = setupRoot.InverseTransformPoint(ball.position);
        ballLocalRotation = Quaternion.Inverse(setupRoot.rotation) * ball.rotation;
    }

    protected void Start()
    {
        // Bis der Raum geladen ist, bleibt alles stehen und die Kugel kann nicht gegriffen werden.
        Freeze();
        SetRayVisible(false);
        waitStartTime = Time.time;
        ShowHint("Raum wird geladen ...");

        if (MRUK.Instance != null)
        {
            // Wird sofort aufgerufen, falls der Raum schon geladen ist.
            MRUK.Instance.RegisterSceneLoadedCallback(OnRoomLoaded);
        }
        else
        {
            Debug.LogWarning("MRLanePlacement: Kein MRUK in der Szene, platziere ohne Raumdaten.", this);
            OnRoomLoaded();
        }
    }

    protected void Update()
    {
        switch (state)
        {
            case PlacementState.WaitingForRoom:
                if (Time.time - waitStartTime > roomTimeout)
                {
                    Debug.LogWarning("MRLanePlacement: Kein Raum geladen (Space Setup fehlt oder Berechtigung verweigert). " +
                                     "Platziere ohne Raumdaten.", this);
                    OnRoomLoaded();
                }
                break;

            case PlacementState.Placing:
                UpdateManualPlacement();
                // A-Taste (rechter Controller): bestätigen.
                if (OVRInput.GetDown(OVRInput.Button.One))
                {
                    ConfirmPlacement();
                }
                // B-Taste: automatische Platzierung statt manueller.
                else if (OVRInput.GetDown(OVRInput.Button.Two))
                {
                    AutoPlace();
                    ConfirmPlacement();
                }
                break;

            case PlacementState.Placed:
                // B-Taste: Bahn neu platzieren.
                if (OVRInput.GetDown(OVRInput.Button.Two))
                {
                    StartManualPlacement();
                    break;
                }
                CheckBallLost();
                break;
        }
    }

    private void OnRoomLoaded()
    {
        if (state != PlacementState.WaitingForRoom)
        {
            return;
        }

        MRUKRoom room = GetRoom();
        floorY = room != null && room.FloorAnchor != null ? room.FloorAnchor.transform.position.y : 0f;
        Debug.Log("MRLanePlacement: Raum " + (room != null ? room.name : "(keiner)") + ", Bodenhöhe " + floorY.ToString("F3"));

        if (autoPlaceOnRoomLoaded)
        {
            AutoPlace();
            ConfirmPlacement();
        }
        else
        {
            StartManualPlacement();
        }
    }

    // Automatische Platzierung: Spieler bleibt stehen, die Bahn zeigt in die Richtung mit dem meisten Platz.
    public void AutoPlace()
    {
        Vector3 standPosition = GetHeadOnFloor();
        Vector3 viewDirection = GetHorizontal(head != null ? head.forward : Vector3.forward, Vector3.forward);
        Vector3 bestDirection = viewDirection;

        MRUKRoom room = GetRoom();
        if (room != null)
        {
            float bestScore = float.NegativeInfinity;
            // Strahlen in Hüfthöhe, damit Tische, Sofas und Wände zählen, aber kein Teppich o. Ä.
            Vector3 origin = new Vector3(standPosition.x, floorY + 0.5f, standPosition.z);
            for (int index = 0; index < autoPlaceDirections; index++)
            {
                Vector3 direction = Quaternion.Euler(0f, 360f * index / autoPlaceDirections, 0f) * Vector3.forward;
                float distance = maxRayDistance * 10f;
                if (room.Raycast(new Ray(origin, direction), distance, out RaycastHit hit))
                {
                    distance = hit.distance;
                }
                // Bei fast gleich viel Platz die Blickrichtung bevorzugen.
                float score = distance + 0.5f * Vector3.Dot(direction, viewDirection);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestDirection = direction;
                }
            }
        }

        yawOffset = 0f;
        SetLanePose(standPosition + bestDirection * approachDistance, Quaternion.LookRotation(bestDirection, Vector3.up));
    }

    // Manuelle Platzierung beginnen: Spiel zurücksetzen, Physik anhalten, Zielstrahl zeigen.
    public void StartManualPlacement()
    {
        ResetGameInstantly();
        Freeze();
        yawOffset = 0f;
        state = PlacementState.Placing;
        SetRayVisible(true);
        ShowHint("Bahn platzieren\n" +
                 "Rechter Controller: auf den Boden zielen\n" +
                 "Stick links/rechts: drehen\n" +
                 "A: bestätigen   B: automatisch");
    }

    // Platzierung abschließen: Startlagen neu speichern, Physik freigeben, neues Spiel.
    public void ConfirmPlacement()
    {
        // Pins und Kugel exakt in ihre Startlage relativ zur Bahn setzen.
        for (int index = 0; index < pinTransforms.Length; index++)
        {
            pinTransforms[index].gameObject.SetActive(true);
            pinTransforms[index].localPosition = pinLocalPositions[index];
            pinTransforms[index].localRotation = pinLocalRotations[index];
        }
        ball.transform.SetPositionAndRotation(setupRoot.TransformPoint(ballLocalPosition), setupRoot.rotation * ballLocalRotation);
        Physics.SyncTransforms();

        pinGroup.SavePositions();
        laneControls.SaveBallStartPose();

        Unfreeze();
        ResetGameInstantly();

        state = PlacementState.Placed;
        SetRayVisible(false);
        ShowHint("B: Bahn neu platzieren");
        Debug.Log("MRLanePlacement: Bahn platziert bei " + setupRoot.position.ToString("F2") +
                  ", Richtung " + setupRoot.eulerAngles.y.ToString("F0") + "°");
    }

    private void UpdateManualPlacement()
    {
        if (rayOrigin == null)
        {
            return;
        }

        // Rechter Thumbstick dreht die Bahn um die Foul-Linie.
        Vector2 stick = OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick);
        if (Mathf.Abs(stick.x) > 0.2f)
        {
            yawOffset += stick.x * rotateSpeed * Time.deltaTime;
        }

        Ray ray = new Ray(rayOrigin.position, rayOrigin.forward);
        if (!TryHitFloor(ray, out Vector3 point))
        {
            DrawRay(ray.origin, ray.origin + ray.direction * 2f);
            return;
        }
        DrawRay(ray.origin, point);

        // Bahn zeigt vom Spieler weg zum Zielpunkt. Steht der Spieler fast auf dem Punkt, zählt die Controllerrichtung.
        Vector3 fromPlayer = point - GetHeadOnFloor();
        fromPlayer.y = 0f;
        Vector3 direction = fromPlayer.sqrMagnitude > 0.09f
            ? fromPlayer.normalized
            : GetHorizontal(rayOrigin.forward, Vector3.forward);

        Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f);
        SetLanePose(point, rotation);
    }

    // Trifft den Boden des gescannten Raums, sonst eine Ebene auf Bodenhöhe.
    private bool TryHitFloor(Ray ray, out Vector3 point)
    {
        MRUKRoom room = GetRoom();
        if (room != null &&
            room.Raycast(ray, maxRayDistance, new LabelFilter(MRUKAnchor.SceneLabels.FLOOR), out RaycastHit hit))
        {
            point = hit.point;
            return true;
        }

        Plane floor = new Plane(Vector3.up, new Vector3(0f, floorY, 0f));
        if (floor.Raycast(ray, out float enter) && enter <= maxRayDistance)
        {
            point = ray.GetPoint(enter);
            return true;
        }

        point = Vector3.zero;
        return false;
    }

    private void SetLanePose(Vector3 foulLineCenter, Quaternion rotation)
    {
        foulLineCenter.y = floorY;
        setupRoot.SetPositionAndRotation(foulLineCenter, rotation);
    }

    // Kugel neben den Anlauf gefallen (dort gibt es keinen Boden-Collider): zurück auf die Ablage.
    private void CheckBallLost()
    {
        if (ball.position.y < floorY - ballLostDepth && !laneControls.IsBallReturning && !laneControls.IsBallHeld)
        {
            laneControls.ReturnBall();
        }
    }

    // Neues Spiel ohne Animationen, damit danach keine Coroutine mehr Pins oder Kugel bewegt.
    private void ResetGameInstantly()
    {
        float resetDuration = pinGroup.resetDuration;
        float returnDuration = laneControls.ballReturnDuration;
        pinGroup.resetDuration = 0f;
        laneControls.ballReturnDuration = 0f;
        laneControls.ResetGame();
        pinGroup.resetDuration = resetDuration;
        laneControls.ballReturnDuration = returnDuration;
    }

    // Pins und Kugel kinematisch, Kugel nicht greifbar. LockKinematic nutzt denselben Zähler wie das Interaction SDK.
    private void Freeze()
    {
        if (frozen)
        {
            return;
        }
        frozen = true;
        foreach (Rigidbody body in bodies)
        {
            body.LockKinematic();
        }
        foreach (IInteractable interactable in ballInteractables)
        {
            interactable.Disable();
        }
    }

    private void Unfreeze()
    {
        if (!frozen)
        {
            return;
        }
        frozen = false;
        foreach (Rigidbody body in bodies)
        {
            body.UnlockKinematic();
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }
        foreach (IInteractable interactable in ballInteractables)
        {
            interactable.Enable();
        }
    }

    private MRUKRoom GetRoom()
    {
        if (MRUK.Instance == null || !MRUK.Instance.IsInitialized)
        {
            return null;
        }
        MRUKRoom room = MRUK.Instance.GetCurrentRoom();
        if (room == null && MRUK.Instance.Rooms.Count > 0)
        {
            room = MRUK.Instance.Rooms[0];
        }
        return room;
    }

    private Vector3 GetHeadOnFloor()
    {
        Vector3 position = head != null ? head.position : Vector3.zero;
        position.y = floorY;
        return position;
    }

    private static Vector3 GetHorizontal(Vector3 direction, Vector3 fallback)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : fallback;
    }

    private void SetRayVisible(bool visible)
    {
        if (rayLine != null)
        {
            rayLine.enabled = visible;
        }
    }

    private void DrawRay(Vector3 from, Vector3 to)
    {
        if (rayLine == null)
        {
            return;
        }
        rayLine.positionCount = 2;
        rayLine.SetPosition(0, from);
        rayLine.SetPosition(1, to);
    }

    private void ShowHint(string text)
    {
        if (hintText != null)
        {
            hintText.text = text;
        }
    }
}
