using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BewareQoL
{
    /// <summary>
    /// Caches road marker positions from the EasyRoads3D network so we can
    /// quickly find the nearest road point when the player gets stuck.
    /// Falls back to scanning for objects with "road" in the name.
    /// </summary>
    internal static class RoadNetwork
    {
        private static List<Vector3> _roadPoints = new List<Vector3>();
        private static List<Vector3> _astarPointsBuffer;
        private static bool _scanned;
        private static float _nextRescan;
        private static string _lastError = string.Empty;

        public static int PointCount => _roadPoints.Count;
        public static bool HasData => _roadPoints.Count > 0;

        public static void Init()
        {
            _nextRescan = Time.unscaledTime + 3f; // Delay first scan until scene is ready
        }

        public static void OnSceneLoaded()
        {
            _roadPoints.Clear();
            _scanned = false;
            _nextRescan = Time.unscaledTime + 3f;
        }

        public static void Tick()
        {
            if (_scanned || Time.unscaledTime < _nextRescan)
                return;

            _scanned = true;
            ScanRoadNetwork();
        }

        /// <summary>
        /// Force an immediate rescan of the road network.
        /// </summary>
        public static void Rescan()
        {
            _roadPoints.Clear();
            _scanned = false;
            ScanRoadNetwork();
        }

        private static void ScanRoadNetwork()
        {
            // Method 1: Find all ERModularRoad components directly and extract
            // their marker + spline points. Every road segment (highways AND
            // small streets) is an ERModularRoad in the EasyRoads3D system.
            try
            {
                Type erModularRoadType = GetTypeByName("EasyRoads3Dv3.ERModularRoad");
                if (erModularRoadType != null)
                {
                    // Use Resources.FindObjectsOfTypeAll to also catch inactive
                    // road components (LOD groups may disable distant roads).
                    // Filter to only include scene objects (not assets/prefabs).
                    UnityEngine.Object[] allObjects = Resources.FindObjectsOfTypeAll(erModularRoadType);
                    int activeCount = 0;
                    foreach (UnityEngine.Object obj in allObjects)
                    {
                        Component roadComp = obj as Component;
                        if (roadComp == null) continue;

                        // Skip assets/prefabs — only process scene instances
                        if (!roadComp.gameObject.scene.IsValid()) continue;

                        activeCount++;
                        Type roadType = roadComp.GetType();

                        // Extract markersExt positions (List<ERMarkerExt>, each with .position)
                        var markersField = roadType.GetField("markersExt");
                        if (markersField != null)
                        {
                            object markersObj = markersField.GetValue(roadComp);
                            if (markersObj is System.Collections.IEnumerable markersEnum)
                            {
                                foreach (object marker in markersEnum)
                                {
                                    if (marker == null) continue;
                                    var posField = marker.GetType().GetField("position");
                                    if (posField != null)
                                    {
                                        object posObj = posField.GetValue(marker);
                                        if (posObj is Vector3 pos)
                                        {
                                            if (pos.y > -500f && pos.y < 500f)
                                                _roadPoints.Add(pos);
                                        }
                                    }
                                }
                            }
                        }

                        // Extract splinePoints (List<Vector3>) — dense points along the road
                        var splineField = roadType.GetField("splinePoints");
                        if (splineField != null)
                        {
                            object splineObj = splineField.GetValue(roadComp);
                            if (splineObj is System.Collections.IEnumerable splineEnum)
                            {
                                foreach (object pt in splineEnum)
                                {
                                    if (pt is Vector3 v)
                                    {
                                        if (v.y > -500f && v.y < 500f)
                                            _roadPoints.Add(v);
                                    }
                                }
                            }
                        }
                    }

                    if (_roadPoints.Count > 0)
                        Plugin.Log.LogInfo("RoadNetwork: cached " + _roadPoints.Count +
                            " points from " + activeCount + " ERModularRoad components (incl. inactive)");
                    else
                        Plugin.Log.LogInfo("RoadNetwork: found " + activeCount + " ERModularRoad components but 0 usable points");
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                Plugin.Log.LogWarning("RoadNetwork: ERModularRoad scan failed: " + ex.Message);
            }

            // Method 2: A* Pathfinding graph nodes. The game uses A* for AI
            // navigation — its graph nodes cover all drivable surfaces
            // (roads, streets, intersections). This is the most reliable
            // source since the graph must exist at runtime for AI to work.
            try
            {
                int beforeCount = _roadPoints.Count;
                ScanAstarGraph();
                int added = _roadPoints.Count - beforeCount;
                if (added > 0)
                    Plugin.Log.LogInfo("RoadNetwork: added " + added + " points from A* pathfinding graph");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("RoadNetwork: A* graph scan failed: " + ex.Message);
            }

            // Method 3: Fallback — find GameObjects with "road" in the name
            if (_roadPoints.Count == 0)
            {
                try
                {
                    GameObject[] allObjects = UnityEngine.Object.FindObjectsOfType<GameObject>();
                    foreach (GameObject go in allObjects)
                    {
                        string name = go.name.ToLowerInvariant();
                        if (name.Contains("road") || name.Contains("street") || name.Contains("highway"))
                        {
                            Vector3 pos = go.transform.position;
                            if (pos.y > -500f && pos.y < 500f)
                                _roadPoints.Add(pos);
                        }
                    }

                    if (_roadPoints.Count > 0)
                        Plugin.Log.LogInfo("RoadNetwork: cached " + _roadPoints.Count + " points from object name scan");
                    else
                        Plugin.Log.LogWarning("RoadNetwork: no road data found. D-pad reset will use raycast fallback.");
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogError("RoadNetwork: fallback scan failed: " + ex);
                }
            }

            Plugin.Log.LogInfo("RoadNetwork: total cached points: " + _roadPoints.Count);

            // Diagnostic: log the bounding box to catch coordinate conversion errors
            if (_roadPoints.Count > 0)
            {
                Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                foreach (Vector3 p in _roadPoints)
                {
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                Plugin.Log.LogInfo("RoadNetwork: bounds min=" + min + " max=" + max +
                    " (size=" + (max - min) + ")");

                // Warn if bounds are absurd (coordinate conversion error)
                Vector3 size = max - min;
                if (size.x > 100000f || size.y > 10000f || size.z > 100000f)
                {
                    Plugin.Log.LogWarning("RoadNetwork: bounds look wrong! Possible Int3 conversion error.");
                }
            }
        }

        /// <summary>
        /// Extracts node positions from the A* Pathfinding Project graph.
        /// Uses AstarPath.active → graphs → GetNodes() → node.position (Int3).
        /// Int3 positions are fixed-point integers; multiply by 0.001 to get
        /// world-space Vector3.
        /// </summary>
        private static void ScanAstarGraph()
        {
            // AstarPath is in the GLOBAL namespace (no "Pathfinding." prefix)
            // in this version of A* Pathfinding Project. GraphNode/NavGraph
            // ARE in the Pathfinding namespace. Inconsistent, but that's how
            // the asset is built.
            Type astarPathType = GetTypeByName("AstarPath") ?? GetTypeByName("Pathfinding.AstarPath");
            if (astarPathType == null)
            {
                Plugin.Log.LogWarning("RoadNetwork: AstarPath type not found");
                return;
            }

            // Get AstarPath.active (static field)
            var activeField = astarPathType.GetField("active");
            if (activeField == null)
            {
                Plugin.Log.LogWarning("RoadNetwork: AstarPath.active field not found");
                return;
            }

            object astarActive = activeField.GetValue(null);
            if (astarActive == null)
            {
                Plugin.Log.LogInfo("RoadNetwork: AstarPath.active is null (no pathfinding in this scene)");
                return;
            }

            // Get graphs property
            var graphsProp = astarPathType.GetProperty("graphs");
            if (graphsProp == null)
            {
                Plugin.Log.LogWarning("RoadNetwork: AstarPath.graphs property not found");
                return;
            }

            Array graphs = graphsProp.GetValue(astarActive, null) as Array;
            if (graphs == null || graphs.Length == 0)
            {
                Plugin.Log.LogInfo("RoadNetwork: no A* graphs found");
                return;
            }

            Plugin.Log.LogInfo("RoadNetwork: scanning " + graphs.Length + " A* graph(s)");

            int totalNodes = 0;
            foreach (object graph in graphs)
            {
                if (graph == null) continue;
                Type graphType = graph.GetType();

                Type graphNodeType = GetTypeByName("Pathfinding.GraphNode");
                if (graphNodeType == null) continue;

                // GraphNode.position — could be a field or property
                FieldInfo posField = graphNodeType.GetField("position");
                PropertyInfo posProp = graphNodeType.GetProperty("position");
                if (posField == null && posProp == null)
                {
                    Plugin.Log.LogWarning("RoadNetwork: GraphNode.position not found");
                    continue;
                }

                int graphNodes = 0;

                // Approach 1: Direct 'nodes' array field (PointGraph has public PointNode[] nodes)
                var nodesField = graphType.GetField("nodes");
                Array nodesArray = nodesField?.GetValue(graph) as Array;

                if (nodesArray != null && nodesArray.Length > 0)
                {
                    int nodeCount = nodesArray.Length;
                    int sampleRate = Math.Max(1, nodeCount / 20000);

                    for (int i = 0; i < nodeCount; i += sampleRate)
                    {
                        object node = nodesArray.GetValue(i);
                        if (node == null) continue;

                        if (TryExtractNodePosition(node, posField, posProp, out Vector3 worldPos))
                        {
                            _roadPoints.Add(worldPos);
                            totalNodes++;
                            graphNodes++;
                        }
                    }

                    Plugin.Log.LogInfo("RoadNetwork: graph " + graphType.Name + " nodes[] had " +
                        nodeCount + " nodes, sampled " + graphNodes + " points (rate 1/" + sampleRate + ")");
                    continue;
                }

                // Approach 2: GetNodes(Action<GraphNode>) via generic delegate
                MethodInfo getNodesAction = null;
                foreach (var m in graphType.GetMethods())
                {
                    if (m.Name != "GetNodes") continue;
                    var parameters = m.GetParameters();
                    if (parameters.Length != 1) continue;

                    Type paramType = parameters[0].ParameterType;
                    if (paramType.IsGenericType &&
                        paramType.GetGenericTypeDefinition() == typeof(Action<>) &&
                        paramType.GetGenericArguments()[0] == graphNodeType)
                    {
                        getNodesAction = m;
                        break;
                    }
                }

                if (getNodesAction != null)
                {
                    _astarPointsBuffer = new List<Vector3>();
                    try
                    {
                        // Build Action<GraphNode> delegate pointing to our generic collector
                        var collectorMethod = typeof(RoadNetwork).GetMethod(
                            nameof(CollectAstarNode),
                            BindingFlags.Static | BindingFlags.NonPublic);
                        var constructed = collectorMethod.MakeGenericMethod(graphNodeType);
                        var actionType = typeof(Action<>).MakeGenericType(graphNodeType);
                        var actionDelegate = Delegate.CreateDelegate(actionType, constructed);

                        getNodesAction.Invoke(graph, new[] { actionDelegate });

                        int nodeCount = _astarPointsBuffer.Count;
                        int sampleRate = Math.Max(1, nodeCount / 20000);
                        for (int i = 0; i < nodeCount; i += sampleRate)
                        {
                            _roadPoints.Add(_astarPointsBuffer[i]);
                            totalNodes++;
                            graphNodes++;
                        }

                        Plugin.Log.LogInfo("RoadNetwork: graph " + graphType.Name + " GetNodes collected " +
                            nodeCount + " nodes, sampled " + graphNodes + " points");
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("RoadNetwork: GetNodes(Action) failed on " + graphType.Name + ": " + ex.Message);
                    }
                    finally
                    {
                        _astarPointsBuffer = null;
                    }
                    continue;
                }

                Plugin.Log.LogWarning("RoadNetwork: no node access method found on " + graphType.Name);
            }
        }

        /// <summary>
        /// Find the nearest drivable position using A* Pathfinding's built-in
        /// GetNearest(). This queries the graph directly at reset time rather
        /// than relying on a pre-cached point cloud, so it works regardless of
        /// graph type (PointGraph, GridGraph, NavMesh, Recast) and always
        /// returns the truly closest node — no sampling gaps.
        ///
        /// Returns false if A* is unavailable in the current scene.
        /// </summary>
        public static bool TryGetNearestAstarNode(Vector3 from, out Vector3 nearest, out float distance)
        {
            nearest = Vector3.zero;
            distance = float.MaxValue;

            try
            {
                Type astarPathType = GetTypeByName("AstarPath") ?? GetTypeByName("Pathfinding.AstarPath");
                if (astarPathType == null) return false;

                var activeField = astarPathType.GetField("active");
                if (activeField == null) return false;

                object astarActive = activeField.GetValue(null);
                if (astarActive == null) return false;

                // Find GetNearest(Vector3) — the simplest overload
                MethodInfo getNearest = null;
                foreach (var m in astarPathType.GetMethods())
                {
                    if (m.Name != "GetNearest") continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(Vector3))
                    {
                        getNearest = m;
                        break;
                    }
                }
                if (getNearest == null) return false;

                object nnInfo = getNearest.Invoke(astarActive, new object[] { from });
                if (nnInfo == null) return false;

                Type nnInfoType = nnInfo.GetType();

                // NNInfo has: node (GraphNode), position (Vector3 — closest point on node),
                // clampedPosition (Vector3). Prefer clampedPosition, then position.
                object resultPos = null;
                var clampedField = nnInfoType.GetField("clampedPosition");
                var posFieldNN = nnInfoType.GetField("position");

                if (clampedField != null)
                    resultPos = clampedField.GetValue(nnInfo);
                if (resultPos == null && posFieldNN != null)
                    resultPos = posFieldNN.GetValue(nnInfo);

                // Fallback: get the node's position
                if (resultPos == null)
                {
                    var nodeField = nnInfoType.GetField("node");
                    object node = nodeField?.GetValue(nnInfo);
                    if (node != null)
                    {
                        Type nodeType = node.GetType();
                        var nodePosField = nodeType.GetField("position");
                        var nodePosProp = nodeType.GetProperty("position");
                        object nodePosObj = nodePosField != null
                            ? nodePosField.GetValue(node)
                            : nodePosProp?.GetValue(node, null);

                        if (nodePosObj != null)
                        {
                            // Int3 → Vector3
                            Type int3Type = nodePosObj.GetType();
                            var xF = int3Type.GetField("x");
                            var yF = int3Type.GetField("y");
                            var zF = int3Type.GetField("z");
                            if (xF != null && yF != null && zF != null)
                            {
                                resultPos = new Vector3(
                                    (int)xF.GetValue(nodePosObj) * 0.001f,
                                    (int)yF.GetValue(nodePosObj) * 0.001f,
                                    (int)zF.GetValue(nodePosObj) * 0.001f);
                            }
                        }
                    }
                }

                if (resultPos is Vector3 vp)
                {
                    nearest = vp;
                    distance = Vector3.Distance(from, vp);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("RoadNetwork: TryGetNearestAstarNode failed: " + ex.Message);
            }

            return false;
        }

        /// <summary>
        /// Find the nearest cached road point to the given position.
        /// </summary>
        public static bool TryGetNearestRoadPoint(Vector3 from, out Vector3 nearest, out float distance)
        {
            nearest = Vector3.zero;
            distance = float.MaxValue;

            if (_roadPoints.Count == 0)
                return false;

            float best = float.MaxValue;
            Vector3 bestPoint = Vector3.zero;

            foreach (Vector3 point in _roadPoints)
            {
                // 3D distance with Y weighted double — prefers roads at the
                // car's elevation over overpasses/bridges directly above/below.
                float dx = point.x - from.x;
                float dy = (point.y - from.y) * 2f;
                float dz = point.z - from.z;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq < best)
                {
                    best = distSq;
                    bestPoint = point;
                }
            }

            nearest = bestPoint;
            distance = Mathf.Sqrt(best);
            return true;
        }

        /// <summary>
        /// Raycast down from slightly above the given position to find the
        /// ground/road surface. Starts close to the point (not 100m up) to
        /// avoid hitting bridges, signs, or tree canopies overhead.
        /// </summary>
        public static bool TryRaycastGround(Vector3 from, out Vector3 groundPoint)
        {
            groundPoint = Vector3.zero;

            // Start 8m above the point — enough to clear small bumps but not
            // high enough to hit overhead structures.
            RaycastHit hit;
            Vector3 origin = new Vector3(from.x, from.y + 8f, from.z);
            if (Physics.Raycast(origin, Vector3.down, out hit, 30f))
            {
                groundPoint = hit.point;
                return true;
            }

            // Secondary: try from higher up in case the point is below ground
            origin = new Vector3(from.x, from.y + 30f, from.z);
            if (Physics.Raycast(origin, Vector3.down, out hit, 80f))
            {
                groundPoint = hit.point;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Extract a world-space Vector3 from a GraphNode's position (Int3).
        /// Int3 stores fixed-point integers; multiply by 0.001 for world units.
        /// </summary>
        private static bool TryExtractNodePosition(object node, FieldInfo posField, PropertyInfo posProp, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (node == null) return false;

            object posObj = posField != null
                ? posField.GetValue(node)
                : posProp?.GetValue(node, null);
            if (posObj == null) return false;

            // Int3 → Vector3: read x/y/z int fields, multiply by PrecisionFactor (0.001)
            Type int3Type = posObj.GetType();
            var xField = int3Type.GetField("x");
            var yField = int3Type.GetField("y");
            var zField = int3Type.GetField("z");
            if (xField == null || yField == null || zField == null) return false;

            int ix = (int)xField.GetValue(posObj);
            int iy = (int)yField.GetValue(posObj);
            int iz = (int)zField.GetValue(posObj);

            worldPos = new Vector3(ix * 0.001f, iy * 0.001f, iz * 0.001f);

            return worldPos.y > -500f && worldPos.y < 500f;
        }

        /// <summary>
        /// Generic callback for GetNodes(Action&lt;GraphNode&gt;). Constructed via
        /// MakeGenericMethod so the delegate signature matches Action&lt;GraphNode&gt;.
        /// </summary>
        private static void CollectAstarNode<T>(T node) where T : class
        {
            if (node == null || _astarPointsBuffer == null) return;

            Type nodeType = typeof(T);
            FieldInfo posField = nodeType.GetField("position");
            PropertyInfo posProp = nodeType.GetProperty("position");

            if (TryExtractNodePosition(node, posField, posProp, out Vector3 worldPos))
            {
                _astarPointsBuffer.Add(worldPos);
            }
        }

        private static Type GetTypeByName(string name)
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
