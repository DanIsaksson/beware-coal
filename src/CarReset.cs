using System;
using System.Reflection;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Resets/teleports the player car using the VehiclePhysics API.
    /// Finds the car via its VPVehicleController component (not by tag, since
    /// the "Player" tag sits on a collider child while the Rigidbody lives on
    /// a parent). Uses VehicleBase.Reposition/HardReposition so wheels,
    /// suspension and internal state stay consistent.
    /// </summary>
    internal static class CarReset
    {
        // Cached reflection handles into VehiclePhysics (obfuscated assembly)
        private static Type _vehicleBaseType;
        private static Component _vehicle;           // The VPVehicleController instance
        private static PropertyInfo _cachedRigidbodyProp;
        private static MethodInfo _repositionMethod;
        private static MethodInfo _hardRepositionMethod;
        private static float _nextVehicleSearch;
        private static string _lastStatus = string.Empty;
        private static float _statusUntil;

        public static string LastStatus => _lastStatus;
        public static bool HasRecentStatus => Time.unscaledTime < _statusUntil;

        // Expose the car's GameObject (the Rigidbody owner) for other modules
        public static GameObject CarObject
        {
            get
            {
                Rigidbody rb = GetCarRigidbody();
                return rb != null ? rb.gameObject : null;
            }
        }

        public static Rigidbody CarRigidbody => GetCarRigidbody();

        public static void Tick()
        {
            if (_vehicle == null && Time.unscaledTime >= _nextVehicleSearch)
            {
                _nextVehicleSearch = Time.unscaledTime + 2f;
                FindVehicle();
            }
        }

        /// <summary>
        /// Find the player vehicle by locating its VPVehicleController component.
        /// Among multiple vehicles, prefer the one tagged "Player" or named "VPP*".
        /// </summary>
        private static bool FindVehicle()
        {
            try
            {
                if (_vehicleBaseType == null)
                {
                    _vehicleBaseType = GetTypeByName("VehiclePhysics.VehicleBase");
                    if (_vehicleBaseType == null)
                    {
                        Plugin.Log.LogWarning("CarReset: VehicleBase type not found");
                        return false;
                    }
                    _cachedRigidbodyProp = _vehicleBaseType.GetProperty("cachedRigidbody");
                    _repositionMethod = _vehicleBaseType.GetMethod("Reposition", new[] { typeof(Vector3), typeof(Quaternion) });
                    _hardRepositionMethod = _vehicleBaseType.GetMethod("HardReposition", new[] { typeof(Vector3), typeof(Quaternion), typeof(bool) });
                }

                UnityEngine.Object[] allVehicles = UnityEngine.Object.FindObjectsOfType(_vehicleBaseType);
                if (allVehicles == null || allVehicles.Length == 0)
                    return false;

                Component best = null;
                foreach (UnityEngine.Object obj in allVehicles)
                {
                    Component c = obj as Component;
                    if (c == null) continue;

                    GameObject go = c.gameObject;
                    string name = go.name;

                    // The player car is "VPP Skoda_2022" — prefer it
                    if (name.Contains("VPP") || name.Contains("Skoda"))
                    {
                        // Check if this or a child has the Player tag
                        if (HasPlayerTagInHierarchy(go))
                        {
                            best = c;
                            break;
                        }
                        if (best == null) best = c;
                    }
                }

                // Fallback: first vehicle with a Player-tagged child
                if (best == null)
                {
                    foreach (UnityEngine.Object obj in allVehicles)
                    {
                        Component c = obj as Component;
                        if (c != null && HasPlayerTagInHierarchy(c.gameObject))
                        {
                            best = c;
                            break;
                        }
                    }
                }

                // Last resort: first vehicle found
                if (best == null && allVehicles.Length > 0)
                    best = allVehicles[0] as Component;

                if (best != null)
                {
                    _vehicle = best;
                    Rigidbody rb = GetCarRigidbody();
                    Plugin.Log.LogInfo("CarReset: found vehicle '" + best.gameObject.name +
                        "' rb=" + (rb != null ? rb.gameObject.name : "NULL"));
                    return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("CarReset: FindVehicle error: " + ex.Message);
            }
            return false;
        }

        private static bool HasPlayerTagInHierarchy(GameObject go)
        {
            try
            {
                if (go.CompareTag("Player")) return true;
                foreach (Transform child in go.GetComponentsInChildren<Transform>())
                {
                    if (child.CompareTag("Player")) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Get the car's Rigidbody via VehicleBase.cachedRigidbody (which itself
        /// uses GetComponentInParent, so it works regardless of hierarchy depth).
        /// </summary>
        public static Rigidbody GetCarRigidbody()
        {
            if (_vehicle == null)
            {
                if (!FindVehicle()) return null;
            }

            try
            {
                if (_cachedRigidbodyProp != null)
                {
                    return _cachedRigidbodyProp.GetValue(_vehicle, null) as Rigidbody;
                }

                // Fallback: GetComponentInParent from the vehicle component
                return _vehicle.GetComponentInParent<Rigidbody>();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("CarReset: GetCarRigidbody error: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Get the vehicle component's transform (for heading etc).
        /// </summary>
        public static Transform GetCarTransform()
        {
            Rigidbody rb = GetCarRigidbody();
            return rb != null ? rb.transform : null;
        }

        public static void TryResetToNearestRoad()
        {
            Rigidbody rb = GetCarRigidbody();
            if (rb == null)
            {
                SetStatus("No player car found");
                Plugin.Log.LogWarning("CarReset: no car Rigidbody found");
                return;
            }

            Vector3 carPos = rb.position;
            Vector3 targetPos = Vector3.zero;
            bool targetSet = false;
            string method = "unknown";

            // Strategy 1: A* GetNearest — queries the pathfinding graph directly.
            // This is the most reliable source since it covers all AI-drivable
            // surfaces and always returns the truly nearest node.
            Vector3 astarNearest;
            float astarDist;
            if (RoadNetwork.TryGetNearestAstarNode(carPos, out astarNearest, out astarDist))
            {
                Plugin.Log.LogInfo("CarReset: A* GetNearest returned " + astarNearest +
                    " (distance " + astarDist.ToString("0") + "m)");

                float maxDist = Plugin.MaxResetDistance.Value;
                if (astarDist <= maxDist)
                {
                    Vector3 groundPoint;
                    if (RoadNetwork.TryRaycastGround(astarNearest, out groundPoint))
                        targetPos = groundPoint;
                    else
                        targetPos = astarNearest;
                    targetSet = true;
                    method = "A* nearest node (" + astarDist.ToString("0") + "m away)";
                }
                else
                {
                    Plugin.Log.LogInfo("CarReset: A* nearest is " + astarDist.ToString("0") +
                        "m away (> " + maxDist + "m), trying cached points");
                }
            }

            // Strategy 2: Cached road points (ERModularRoad markers/splines)
            if (!targetSet)
            {
                Vector3 nearestRoad;
                float distance;
                bool foundRoad = RoadNetwork.TryGetNearestRoadPoint(carPos, out nearestRoad, out distance);

                Plugin.Log.LogInfo("CarReset: car at " + carPos + ", road points cached: " +
                    RoadNetwork.PointCount + ", foundRoad=" + foundRoad +
                    (foundRoad ? ", nearest=" + distance.ToString("0") + "m" : ""));

                float maxDist = Plugin.MaxResetDistance.Value;
                if (foundRoad && distance > maxDist)
                {
                    Plugin.Log.LogInfo("CarReset: nearest cached road is " + distance.ToString("0") +
                        "m away (> " + maxDist + "m). Trying local surface search instead.");

                    Vector3 localGround;
                    if (TryFindLocalGround(rb, out localGround))
                    {
                        targetPos = localGround;
                        targetSet = true;
                        method = "local surface (cached road too far: " + distance.ToString("0") + "m)";
                    }
                }
                else if (foundRoad)
                {
                    Vector3 groundPoint;
                    if (RoadNetwork.TryRaycastGround(nearestRoad, out groundPoint))
                        targetPos = groundPoint;
                    else
                        targetPos = nearestRoad;
                    targetSet = true;
                    method = "road marker (" + distance.ToString("0") + "m away)";
                }
            }

            // Strategy 3: Local raycast fallback
            if (!targetSet)
            {
                Vector3 forwardOffset = rb.transform.forward * 5f;
                Vector3 groundPoint;
                if (RoadNetwork.TryRaycastGround(carPos + forwardOffset, out groundPoint))
                {
                    targetPos = groundPoint;
                    targetSet = true;
                    method = "raycast fallback";
                }
                else
                {
                    SetStatus("Could not find road surface");
                    return;
                }
            }

            float heading = rb.transform.eulerAngles.y;
            float heightOffset = Plugin.ResetHeightOffset.Value;
            Vector3 newPos = new Vector3(targetPos.x, targetPos.y + heightOffset, targetPos.z);
            Quaternion newRot = Quaternion.Euler(0f, heading, 0f);

            TeleportInternal(newPos, newRot);
            SetStatus("Car reset via " + method);
            Plugin.Log.LogInfo("CarReset: reset to " + newPos + " via " + method);
        }

        /// <summary>
        /// Find a local ground surface near the car by raycasting straight down
        /// from its current position. Used when the nearest cached road point is
        /// too far away (e.g. inside a garage) — instead of teleporting to a
        /// distant highway, just place the car upright on the local floor.
        /// </summary>
        private static bool TryFindLocalGround(Rigidbody rb, out Vector3 groundPoint)
        {
            groundPoint = Vector3.zero;
            Vector3 carPos = rb.position;

            // Raycast straight down from slightly above the car
            RaycastHit hit;
            Vector3 origin = new Vector3(carPos.x, carPos.y + 3f, carPos.z);
            if (Physics.Raycast(origin, Vector3.down, out hit, 20f))
            {
                // Check the surface is reasonably flat (not a wall or steep slope)
                if (hit.normal.y > 0.5f)
                {
                    groundPoint = hit.point;
                    return true;
                }
            }

            // Try a small forward offset in case the car is clipping into something
            Vector3 forwardOrigin = new Vector3(
                carPos.x + rb.transform.forward.x * 3f,
                carPos.y + 3f,
                carPos.z + rb.transform.forward.z * 3f);
            if (Physics.Raycast(forwardOrigin, Vector3.down, out hit, 20f))
            {
                if (hit.normal.y > 0.5f)
                {
                    groundPoint = hit.point;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// "Unstuck" escape for chase situations — when the enemy car pins you
        /// against something. Moves the car ~10m ahead along the nearest road
        /// in the direction you're facing, rather than just resetting in place.
        ///
        /// Uses A* GetNearest twice: once at the car's position, once at a probe
        /// point ahead, to determine the road's direction. Then moves along that
        /// direction (flipped to match the car's facing) and snaps to the surface.
        /// </summary>
        public static void TryUnstuck()
        {
            Rigidbody rb = GetCarRigidbody();
            if (rb == null)
            {
                SetStatus("No player car found");
                return;
            }

            Vector3 carPos = rb.position;
            Vector3 carForward = rb.transform.forward;
            carForward.y = 0f;
            if (carForward.sqrMagnitude < 0.01f)
                carForward = Vector3.forward;
            carForward.Normalize();

            float unstuckDist = Plugin.UnstuckDistance.Value;
            Vector3 targetPos = Vector3.zero;
            bool targetSet = false;
            string method = "unknown";

            // Strategy 1: Use A* to find road direction, then move along it
            Vector3 p1, p2;
            float d1, d2;
            if (RoadNetwork.TryGetNearestAstarNode(carPos, out p1, out d1))
            {
                // Probe ahead in the car's facing direction to find the road's heading
                Vector3 probePos = p1 + carForward * 15f;
                if (RoadNetwork.TryGetNearestAstarNode(probePos, out p2, out d2))
                {
                    Vector3 roadDir = p2 - p1;
                    roadDir.y = 0f;
                    if (roadDir.sqrMagnitude > 0.01f)
                    {
                        roadDir.Normalize();

                        // Flip road direction to match the car's facing
                        if (Vector3.Dot(roadDir, carForward) < 0f)
                            roadDir = -roadDir;

                        Vector3 alongRoad = p1 + roadDir * unstuckDist;

                        Vector3 groundPoint;
                        if (RoadNetwork.TryRaycastGround(alongRoad, out groundPoint))
                            targetPos = groundPoint;
                        else
                            targetPos = alongRoad;

                        targetSet = true;
                        method = "unstuck along road (" + unstuckDist.ToString("0") + "m ahead)";
                        Plugin.Log.LogInfo("CarReset: unstuck via A* road direction, p1=" + p1 +
                            " p2=" + p2 + " dir=" + roadDir + " target=" + targetPos);
                    }
                }

                // Fallback within A*: if probe failed, just move from p1 in car's facing direction
                if (!targetSet)
                {
                    Vector3 aheadPos = p1 + carForward * unstuckDist;
                    Vector3 groundPoint;
                    if (RoadNetwork.TryRaycastGround(aheadPos, out groundPoint))
                        targetPos = groundPoint;
                    else
                        targetPos = aheadPos;
                    targetSet = true;
                    method = "unstuck ahead of nearest node";
                }
            }

            // Strategy 2: No A* — just move forward from current position and snap to ground
            if (!targetSet)
            {
                Vector3 aheadPos = carPos + carForward * unstuckDist;
                Vector3 groundPoint;
                if (RoadNetwork.TryRaycastGround(aheadPos, out groundPoint))
                {
                    targetPos = groundPoint;
                    targetSet = true;
                    method = "unstuck forward raycast";
                }
                else
                {
                    // Last resort: move forward without raycast, use current Y
                    targetPos = new Vector3(aheadPos.x, carPos.y, aheadPos.z);
                    targetSet = true;
                    method = "unstuck forward (no ground hit)";
                }
            }

            if (!targetSet)
            {
                SetStatus("Unstuck failed");
                return;
            }

            // Apply: keep current heading, zero velocity, small height offset
            float heading = rb.transform.eulerAngles.y;
            float heightOffset = Plugin.ResetHeightOffset.Value;
            Vector3 newPos = new Vector3(targetPos.x, targetPos.y + heightOffset, targetPos.z);
            Quaternion newRot = Quaternion.Euler(0f, heading, 0f);

            TeleportInternal(newPos, newRot);
            SetStatus("Unstuck! " + method);
            Plugin.Log.LogInfo("CarReset: unstuck to " + newPos + " via " + method);
        }

        /// <summary>
        /// Teleport the car to an arbitrary world position.
        /// </summary>
        public static bool TeleportCar(Vector3 position, float headingDegrees = -1f)
        {
            Rigidbody rb = GetCarRigidbody();
            if (rb == null)
            {
                SetStatus("No player car found");
                return false;
            }

            float heading = headingDegrees >= 0f ? headingDegrees : rb.transform.eulerAngles.y;
            float heightOffset = Plugin.ResetHeightOffset.Value;
            Vector3 newPos = new Vector3(position.x, position.y + heightOffset, position.z);
            Quaternion newRot = Quaternion.Euler(0f, heading, 0f);

            TeleportInternal(newPos, newRot);
            SetStatus("Teleported to " + newPos);
            Plugin.Log.LogInfo("CarReset: teleported to " + newPos);
            return true;
        }

        /// <summary>
        /// Flip the car upright without moving it.
        /// </summary>
        public static bool FlipUpright()
        {
            Rigidbody rb = GetCarRigidbody();
            if (rb == null)
            {
                SetStatus("No player car found");
                return false;
            }

            float heading = rb.transform.eulerAngles.y;
            Vector3 pos = rb.position;
            TeleportInternal(pos, Quaternion.Euler(0f, heading, 0f));
            SetStatus("Car flipped upright");
            return true;
        }

        /// <summary>
        /// Core teleport: zero velocities, then use VehicleBase.Reposition so the
        /// physics system updates wheels/suspension. Falls back to raw transform
        /// manipulation if the API call fails.
        /// </summary>
        private static void TeleportInternal(Vector3 position, Quaternion rotation)
        {
            Rigidbody rb = GetCarRigidbody();
            if (rb == null) return;

            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;

            bool apiUsed = false;
            if (_vehicle != null && _repositionMethod != null)
            {
                try
                {
                    _repositionMethod.Invoke(_vehicle, new object[] { position, rotation });
                    apiUsed = true;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("CarReset: Reposition API failed: " + ex.Message + "; using raw transform");
                }
            }

            if (!apiUsed)
            {
                // Raw fallback: set both Rigidbody and transform
                rb.position = position;
                rb.rotation = rotation;
                rb.transform.position = position;
                rb.transform.rotation = rotation;
            }
        }

        private static void SetStatus(string status)
        {
            _lastStatus = status;
            _statusUntil = Time.unscaledTime + 3f;
        }

        internal static Type GetTypeByName(string name)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type t = assembly.GetType(name);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }
    }
}
