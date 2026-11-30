var pl = UnityEngine.Object.FindFirstObjectByType<MRLanePlacement>();
pl.StartManualPlacement();
// Simuliert manuelles Zielen: Foul-Linie bei (2, 0, -1), Bahn um 135° gedreht
pl.transform.SetPositionAndRotation(new Vector3(2f, 0f, -1f), Quaternion.Euler(0f, 135f, 0f));
pl.ConfirmPlacement();
var lc = UnityEngine.Object.FindFirstObjectByType<LaneControls>();
return "state=" + pl.State + " ball=" + lc.ball.position.ToString("F2") + " pin1=" + GameObject.Find("Pin_1").transform.position.ToString("F2") + " kin=" + lc.ball.isKinematic;
