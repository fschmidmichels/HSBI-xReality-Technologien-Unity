using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// Hauptmenü in Mixed Reality: Die Buttons rufen LoadScene mit dem Szenennamen auf.
// Bedienung über das Interaction SDK, mit Hand-Tracking und Controllern:
// antippen (Poke) oder mit dem Strahl zielen und auswählen (Pinch bzw. Trigger).
//
// Das Menü folgt dem Spieler "träge" (Lazy Follow): Dreht er sich weiter als maxAngle vom Menü weg
// oder entfernt er sich weiter als maxDistance, gleitet es nach kurzer Wartezeit wieder vor ihn.
// Kleine Kopfbewegungen lassen das Menü stehen, damit es sich gut bedienen lässt.
public class SceneMenu : MonoBehaviour
{
    [Tooltip("Kopf des Spielers (CenterEyeAnchor). Das Menü wird beim Start davor gestellt.")]
    public Transform head;

    [Tooltip("Abstand des Menüs vor dem Kopf in Metern.")]
    public float distance = 0.7f;

    [Tooltip("Höhe der Menümitte unter Augenhöhe in Metern.")]
    public float belowEyes = 0.15f;

    [Tooltip("Augenhöhe in Metern, falls das Tracking keine gültige Kopfhöhe liefert.")]
    public float fallbackEyeHeight = 1.5f;

    [Header("Neu platzieren")]
    [Tooltip("Menü neu platzieren, wenn der Spieler sich zu weit wegdreht.")]
    public bool followPlayer = true;

    [Tooltip("Ab diesem Winkel (Grad, waagerecht) zwischen Blickrichtung und Menü gilt der Spieler als weggedreht.")]
    [Range(10f, 180f)]
    public float maxAngle = 50f;

    [Tooltip("Ab diesem Abstand (Meter, waagerecht) zwischen Kopf und Menü wird es ebenfalls neu platziert.")]
    public float maxDistance = 1.5f;

    [Tooltip("So lange (Sekunden) muss der Spieler weggedreht sein, bevor das Menü nachkommt. Verhindert Zappeln bei kurzen Blicken.")]
    [Min(0f)]
    public float delay = 0.6f;

    [Tooltip("Dauer der Bewegung zur neuen Position in Sekunden.")]
    [Min(0.01f)]
    public float moveDuration = 0.5f;

    private bool loading;
    private bool placed;
    private float awayTime;
    private Coroutine moveRoutine;

    protected IEnumerator Start()
    {
        // Ein paar Frames warten, bis das Tracking eine gültige Kopfposition liefert.
        for (int frame = 0; frame < 10; frame++)
        {
            yield return null;
        }
        PlaceInFrontOfHead();
        placed = true;
    }

    protected void Update()
    {
        if (!followPlayer || !placed || head == null || moveRoutine != null)
        {
            return;
        }

        if (IsPlayerAway())
        {
            awayTime += Time.deltaTime;
            if (awayTime >= delay)
            {
                awayTime = 0f;
                GetTargetPose(out Vector3 position, out Quaternion rotation);
                moveRoutine = StartCoroutine(MoveTo(position, rotation));
            }
        }
        else
        {
            awayTime = 0f;
        }
    }

    // True, wenn der Spieler sich zu weit vom Menü weggedreht oder entfernt hat.
    public bool IsPlayerAway()
    {
        Vector3 toMenu = transform.position - head.position;
        toMenu.y = 0f;
        if (toMenu.magnitude > maxDistance)
        {
            return true;
        }
        Vector3 forward = GetHorizontalForward();
        // Steht der Kopf fast über dem Menü, ist der Winkel nicht aussagekräftig.
        if (toMenu.sqrMagnitude < 0.01f)
        {
            return false;
        }
        return Vector3.Angle(forward, toMenu) > maxAngle;
    }

    // Stellt das Menü sofort vor den Kopf, aufrecht und dem Spieler zugewandt.
    public void PlaceInFrontOfHead()
    {
        if (head == null)
        {
            return;
        }
        GetTargetPose(out Vector3 position, out Quaternion rotation);
        transform.SetPositionAndRotation(position, rotation);
    }

    private void GetTargetPose(out Vector3 position, out Quaternion rotation)
    {
        Vector3 forward = GetHorizontalForward();
        Vector3 eyes = head.position;
        // Ohne Tracking (z. B. im Editor ohne Brille) liegt der Kopf auf dem Boden: übliche Augenhöhe annehmen.
        if (eyes.y < 0.5f)
        {
            eyes.y = fallbackEyeHeight;
        }
        position = eyes + forward * distance + Vector3.down * belowEyes;
        rotation = Quaternion.LookRotation(forward, Vector3.up);
    }

    private Vector3 GetHorizontalForward()
    {
        Vector3 forward = head.forward;
        forward.y = 0f;
        // Schaut der Spieler senkrecht nach oben oder unten, hilft head.up als Ersatz für die Richtung.
        if (forward.sqrMagnitude < 0.0001f)
        {
            forward = head.up;
            forward.y = 0f;
        }
        return forward.sqrMagnitude < 0.0001f ? Vector3.forward : forward.normalized;
    }

    // Gleitet weich zur neuen Pose (langsam anfahren, langsam abbremsen).
    private IEnumerator MoveTo(Vector3 targetPosition, Quaternion targetRotation)
    {
        Vector3 startPosition = transform.position;
        Quaternion startRotation = transform.rotation;
        float time = 0f;
        while (time < moveDuration)
        {
            time += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, time / moveDuration);
            transform.SetPositionAndRotation(Vector3.Lerp(startPosition, targetPosition, t),
                                             Quaternion.Slerp(startRotation, targetRotation, t));
            yield return null;
        }
        transform.SetPositionAndRotation(targetPosition, targetRotation);
        moveRoutine = null;
    }

    public void LoadScene(string sceneName)
    {
        if (loading)
        {
            return;
        }
        if (!Application.CanStreamedLevelBeLoaded(sceneName))
        {
            Debug.LogError("SceneMenu: Szene '" + sceneName + "' ist nicht in der Build-Liste.", this);
            return;
        }
        loading = true;
        SceneManager.LoadSceneAsync(sceneName);
    }
}
