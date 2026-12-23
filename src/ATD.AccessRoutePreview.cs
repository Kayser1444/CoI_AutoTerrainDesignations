using System;
using System.Collections.Generic;
using AutoTerrainDesignations.Access;
using AutoTerrainDesignations.Access.Reduction;
using AutoTerrainDesignations.Access.Worker;
using Mafi;
using Mafi.Core.Terrain;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.Ui;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;
using Mafi.Unity.UiToolkit.Library.FloatingPanel;
using UnityEngine;

namespace AutoTerrainDesignations
{
    public static partial class AutoDepthDesignation
    {
        // A dedicated floater keeps the decision available if another game
        // notification replaces the shared progress toast or the player hid it.
        private static NotificationToast? s_routePanel;
        private static AccessSearchExecutionOutcome? s_previewRoute;
        private static AccessSearchStage s_previewStage;

        private static string AccessStageTitle(AccessSearchStage stage) => stage switch
        {
            AccessSearchStage.Local => AtdLocalization.AccessLocalRefinement.TranslatedString,
            AccessSearchStage.Wider => AtdLocalization.AccessWiderSearch.TranslatedString,
            AccessSearchStage.FullAStar => AtdLocalization.AccessFullAStar.TranslatedString,
            AccessSearchStage.FullDijkstra => AtdLocalization.AccessFullDijkstra.TranslatedString,
            _ => AtdLocalization.AccessGuidedSearch.TranslatedString
        };
        private static readonly List<Vector3> s_previewPath = new();
        private static readonly List<Vector3> s_previewWork = new();
        private static readonly List<Vector3> s_coarseRoute = new();
        private static readonly List<(Vector3 From, Vector3 To)> s_corridorEdges = new();

        private static void ClearGlobalAccessPreview()
        {
            s_coarseRoute.Clear();
            s_corridorEdges.Clear();
        }

        // Cache terrain-space geometry once. The active search owns this
        // preview. No worker or camera repaint needs to read live terrain.
        private static void ShowGlobalAccessPreview(IEnumerable<Tile2i> route,
            AccessTileCoverage origins, TerrainManager terrain)
        {
            ClearGlobalAccessPreview();
            foreach (var tile in route)
                s_coarseRoute.Add(Project(tile));
            foreach (var edge in GlobalAccessPlanner.CorridorEdges(origins))
                s_corridorEdges.Add((Project(edge.From), Project(edge.To)));

            Vector3 Project(Tile2i tile) => new Vector3(tile.X * 2f,
                terrain.GetHeight(tile).ToUnityUnits() + 0.6f, tile.Y * 2f);
        }

        private static readonly List<(Vector3 From, Vector3 To)> s_blockedEdges = new();
        private static float s_highlightUntil;

        private static void ClearAccessHighlight() => s_blockedEdges.Clear();

        internal static void FocusNextBlockedCluster()
        {
            if (s_blockedClusters.Count == 0 || s_desigManager == null || s_uiContext == null) return;
            int last = s_lastFocusedCluster.HasValue
                ? s_blockedClusters.FindIndex(c => c.Contains(s_lastFocusedCluster.Value)) : -1;
            var cluster = s_blockedClusters[(last + 1) % s_blockedClusters.Count];
            // A concave cluster's midpoint can be empty. Pan to actual work.
            double x = 0, y = 0;
            foreach (var t in cluster) { x += t.X; y += t.Y; }
            x /= cluster.Count;
            y /= cluster.Count;
            Tile2i center = cluster[0];
            double nearest = double.MaxValue;
            foreach (var t in cluster)
            {
                double d = (t.X - x) * (t.X - x) + (t.Y - y) * (t.Y - y);
                if (d >= nearest) continue;
                center = t;
                nearest = d;
            }
            s_lastFocusedCluster = center;
            s_uiContext.CameraController.PanTo((center + new RelTile2i(2, 2)).CenterTile2f);
            var terrain = s_desigManager.TerrainManager;
            ClearAccessHighlight();
            foreach (var edge in GlobalAccessPlanner.CorridorEdges(AccessTileCoverage.Create(cluster)))
                if (terrain.IsValidCoord(edge.From) && terrain.IsValidCoord(edge.To))
                    s_blockedEdges.Add((Project(edge.From), Project(edge.To)));
            s_highlightUntil = Time.unscaledTime + 6f;
            LogDebug($"[ATD Access Alert] focused={center} squares={cluster.Count} clusters={s_blockedClusters.Count}");

            Vector3 Project(Tile2i tile) => new Vector3(tile.X * 2f,
                terrain.GetHeight(tile).ToUnityUnits() + 0.6f, tile.Y * 2f);
        }

        private static void DrawBlockedAccessHighlight()
        {
            if (s_blockedEdges.Count == 0 || UnityEngine.Event.current.type != EventType.Repaint) return;
            if (Time.unscaledTime >= s_highlightUntil || !AutoTerrainDesignationsMod.RampNotificationsEnabled)
            {
                ClearAccessHighlight();
                return;
            }
            Camera camera = Camera.main;
            if (camera == null) return;
            var previous = GUI.color;
            var matrix = GUI.matrix;
            try
            {
                foreach (var edge in s_blockedEdges)
                {
                    var a = camera.WorldToScreenPoint(edge.From);
                    var b = camera.WorldToScreenPoint(edge.To);
                    if (a.z <= 0 || b.z <= 0) continue;
                    DrawRouteSegment(new Vector2(a.x, Screen.height - a.y),
                        new Vector2(b.x, Screen.height - b.y), new Color(1f, 0.5f, 0.08f), 3f, matrix);
                }
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.color = previous;
            }
        }

        private static void DrawGlobalAccessPreview()
        {
            if (s_coarseRoute.Count == 0 || s_previewRoute != null || s_terrainAnalysisToastHidden
                || s_accesswayManagerSuspendedForSave || UnityEngine.Event.current.type != EventType.Repaint)
                return;
            Camera camera = Camera.main;
            if (camera == null) return;
            Color previous = GUI.color;
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                var purple = new Color(0.82f, 0.54f, 1f, 0.95f);
                var gold = new Color(1f, 0.76f, 0.12f);
                foreach (var edge in s_corridorEdges)
                    Segment(edge.From, edge.To, purple, 2f);
                for (int i = 1; i < s_coarseRoute.Count; i++)
                    Segment(s_coarseRoute[i - 1], s_coarseRoute[i], gold, 3f);
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.color = previous;
            }

            void Segment(Vector3 from, Vector3 to, Color color, float width)
            {
                Vector3 a = camera.WorldToScreenPoint(from);
                Vector3 b = camera.WorldToScreenPoint(to);
                if (a.z <= 0f || b.z <= 0f || Mathf.Max(a.x, b.x) < -4f
                    || Mathf.Min(a.x, b.x) > Screen.width + 4f || Mathf.Max(a.y, b.y) < -4f
                    || Mathf.Min(a.y, b.y) > Screen.height + 4f) return;
                DrawRouteSegment(new Vector2(a.x, Screen.height - a.y),
                    new Vector2(b.x, Screen.height - b.y), color, width, matrix);
            }
        }

        private static void DrawRouteSegment(Vector2 from, Vector2 to, Color color,
            float width, Matrix4x4 matrix)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude + 2f;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            GUI.color = new Color(0.02f, 0.09f, 0.12f, 0.85f);
            GUI.DrawTexture(new Rect(from.x - 1, from.y - width, length, width * 2f), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(from.x - 1, from.y - width / 2f, length, width), Texture2D.whiteTexture);
            GUI.matrix = matrix;
        }

        private static bool ShowAccessRoutePreview(ATDAccesswayManager manager,
            ATDAccesswayRequestHandle? handle)
        {
            if (s_uiRoot == null || handle?.Work is not ATDAccesswayCoroutineWork work
                || work.RouteReview is not AccessRouteReview review
                || review.Accepted != null
                || review.Displayed is not AccessSearchExecutionOutcome shown)
                return false;
            var stage = review.Stage;
            if (s_routePanel != null && ReferenceEquals(s_previewRoute, shown) && stage == s_previewStage)
                return true;

            try
            {
                HideAccesswayManagerToast();
                if (s_routePanel == null)
                {
                    var panel = new NotificationToast();
                    s_uiRoot.AddFloatingComponent(panel);
                    s_routePanel = panel;
                }
                var title = new LocStrFormatted(string.Format(
                    AtdLocalization.HybridAccessStage.TranslatedString, AccessStageTitle(stage)));
                AccessSearchResult route = shown.SearchResult;
                var stats = new LocStrFormatted(string.Format(
                    AtdLocalization.HybridAccessStats.TranslatedString,
                    route.Cost, route.TraversalCost, route.GeneratedWorkCost));
                var column = new Column();
                column.Tooltip(AtdLocalization.HybridAccessLegend.AsFormatted);
                column.Add(new Label(title).FontSize(16).NoTextWrap(),
                    new Label(stats).FontSize(14).NoTextWrap());
                s_routePanel.ShowGeneral(title, showForever: true);
                s_routePanel.Body.SetChildren(column,
                    new ButtonIcon(Button.General, "Assets/Unity/UserInterface/Toolbar/MapPin.svg",
                        () => s_uiContext?.CameraController.PanTo(route.StartOrigin.CenterTile2f))
                        .IconSize(16.px()).MarginLeft(8.pt())
                        .Tooltip(AtdLocalization.ZoomToAccessActionTooltip.AsFormatted),
                    new ButtonText(Button.Primary, AtdLocalization.HybridAccessAccept.AsFormatted, () =>
                    {
                        if (StillShowing()) review.TryAccept(shown);
                    }).MarginLeft(8.pt()),
                    new ButtonText(Button.General, AtdLocalization.HybridAccessCancel.AsFormatted, () =>
                    {
                        if (StillShowing()) manager.Cancel(handle, "UserCancelled");
                    }).MarginLeft(8.pt()));

                bool StillShowing() => !s_accesswayManagerSuspendedForSave
                    && ReferenceEquals(s_previewRoute, shown) && ReferenceEquals(handle.Work, work)
                    && ReferenceEquals(work.RouteReview, review) && review.Accepted == null;

                if (!ReferenceEquals(s_previewRoute, shown))
                    BuildAccessRouteOverlay(shown);
                s_previewRoute = shown;
                s_previewStage = stage;
                return true;
            }
            catch (Exception ex)
            {
                // A failed prompt must never place a route or strand the queue.
                HideAccessRoutePreview();
                manager.Cancel(handle, "RouteReviewUnavailable");
                s_log.Exception(ex, "ATD access route preview");
                return false;
            }
        }

        private static void HideAccessRoutePreview()
        {
            s_previewRoute = null;
            s_previewPath.Clear();
            s_previewWork.Clear();
            if (s_routePanel == null) return;
            try
            {
                s_routePanel.Hide();
                s_routePanel.Body.Clear();
            }
            catch (Exception ex)
            {
                // The UI root can already have been disposed during world teardown.
                s_routePanel = null;
                LogExperimentalAccessDebug("[ATD Access] preview cleanup: " + ex.Message);
            }
        }

        private static void BuildAccessRouteOverlay(AccessSearchExecutionOutcome shown)
        {
            s_previewPath.Clear();
            s_previewWork.Clear();
            var terrain = s_desigManager?.TerrainManager;
            if (terrain == null)
                throw new InvalidOperationException("Access route cannot be displayed.");

            // Project onto current terrain so a future ramp deep below the
            // surface can be inspected before any excavation has happened.
            foreach (var point in AccessRouteReview.PreviewPoints(shown.SearchResult))
                Add(s_previewPath, point.Tile, point.Offset);
            foreach (var cell in shown.Plan.Designations)
                Add(s_previewWork, cell.Origin + new RelTile2i(2, 2), 0f);
            foreach (var cleanup in shown.Plan.CleanupOrigins)
                Add(s_previewWork, cleanup.Origin + new RelTile2i(2, 2), 0f);

            void Add(List<Vector3> points, Tile2i tile, float offset)
            {
                if (!terrain.IsValidCoord(tile)) return;
                points.Add(new Vector3((tile.X + offset) * 2f,
                    terrain.GetHeight(tile).ToUnityUnits() + 0.6f, (tile.Y + offset) * 2f));
            }
        }

        private static void DrawAccessRoutePreview()
        {
            if (s_previewRoute == null || UnityEngine.Event.current.type != EventType.Repaint)
                return;
            var camera = Camera.main;
            if (camera == null) return;
            Color previous = GUI.color;
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                Vector2? last = null;
                foreach (Vector3 point in s_previewPath)
                {
                    Vector3 screen = camera.WorldToScreenPoint(point);
                    if (screen.z <= 0f) { last = null; continue; }
                    var next = new Vector2(screen.x, Screen.height - screen.y);
                    if (last.HasValue)
                        DrawRouteSegment(last.Value, next, Color.cyan, 3f, matrix);
                    last = next;
                }
                foreach (Vector3 point in s_previewWork)
                {
                    Vector3 screen = camera.WorldToScreenPoint(point);
                    if (screen.z <= 0f) continue;
                    GUI.color = Color.black;
                    GUI.DrawTexture(new Rect(screen.x - 4, Screen.height - screen.y - 4, 8, 8), Texture2D.whiteTexture);
                    GUI.color = new Color(1f, 0.76f, 0.12f);
                    GUI.DrawTexture(new Rect(screen.x - 3, Screen.height - screen.y - 3, 6, 6), Texture2D.whiteTexture);
                }
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.color = previous;
            }
        }
    }
}
