#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using CityTwin.Calibration;

namespace CityTwin.Tests
{
    public class TableSetupTests
    {
        [Test]
        public void Find_IsCaseInsensitive_AndNullForUnknown()
        {
            Assert.That(TableSetups.Find("TestRig"), Is.SameAs(TableSetups.TestRig));
            Assert.That(TableSetups.Find(" pilot "), Is.SameAs(TableSetups.Pilot));
            Assert.That(TableSetups.Find("Circle"), Is.SameAs(TableSetups.Circle));
            Assert.That(TableSetups.Find("nope"), Is.Null);
            Assert.That(TableSetups.Find(null), Is.Null);
        }

        [Test]
        public void LaunchOption_BothForms()
        {
            Assert.That(TableSetups.FromLaunchOptions(new[] { "game.exe", "-tableSetup", "testrig" }), Is.EqualTo("testrig"));
            Assert.That(TableSetups.FromLaunchOptions(new[] { "game.exe", "-tablesetup=pilot" }), Is.EqualTo("pilot"));
            Assert.That(TableSetups.FromLaunchOptions(new[] { "game.exe", "-tableSetup" }), Is.Null);
            Assert.That(TableSetups.FromLaunchOptions(new[] { "game.exe", "-batchmode" }), Is.Null);
        }

        [Test]
        public void Resolve_InGameSwitchThenLaunchOptionThenLastChoiceThenDefault()
        {
            string source;
            var args = new[] { "game.exe", "-tableSetup", "testrig" };
            Assert.That(TableSetups.Resolve("pilot", args, "testrig", "testrig", out source), Is.SameAs(TableSetups.Pilot),
                "a switch made in game this run beats the launch option, or the reload would undo it");
            Assert.That(source, Is.EqualTo("switched in game"));

            Assert.That(TableSetups.Resolve(null, args, "pilot", "pilot", out source), Is.SameAs(TableSetups.TestRig));
            StringAssert.Contains("launch option", source);

            Assert.That(TableSetups.Resolve(null, new[] { "game.exe" }, "testrig", "pilot", out source), Is.SameAs(TableSetups.TestRig));
            Assert.That(source, Is.EqualTo("last choice"));

            Assert.That(TableSetups.Resolve(null, new[] { "game.exe" }, null, "testrig", out source), Is.SameAs(TableSetups.TestRig));
            Assert.That(source, Is.EqualTo("default"));

            Debug.unityLogger.logEnabled = false; // unknown ids log a warning by design
            try
            {
                var bogus = new[] { "game.exe", "-tableSetup", "bogus" };
                Assert.That(TableSetups.Resolve("nope", bogus, "garbage", "also-garbage", out source), Is.SameAs(TableSetups.Pilot));
            }
            finally { Debug.unityLogger.logEnabled = true; }
        }

        [Test]
        public void PlayAreas_PilotRunsOnlyGame1()
        {
            Assert.That(TableSetups.Pilot.RunsPlayArea(0), Is.True);
            for (int i = 1; i < 4; i++) Assert.That(TableSetups.Pilot.RunsPlayArea(i), Is.False, $"game {i + 1}");
            for (int i = 0; i < 4; i++) Assert.That(TableSetups.TestRig.RunsPlayArea(i), Is.True, $"game {i + 1}");
            for (int i = 0; i < 4; i++) Assert.That(TableSetups.Circle.RunsPlayArea(i), Is.True, $"circle game {i + 1}");
            Assert.That(TableSetups.Pilot.PlayAreaList, Is.EqualTo("1"));
            Assert.That(TableSetups.TestRig.PlayAreaList, Is.EqualTo("1, 2, 3, 4"));
            Assert.That(TableSetups.Circle.PlayAreaList, Is.EqualTo("1, 2, 3, 4"));
        }

        [Test]
        public void FourWedges_SitOnFourSidesOfOneCircle()
        {
            // Fan art hangs below the circle centre in the prefab. After seating, the four centres
            // must be down, right, up and left, far enough apart that the fans do not stack.
            var circleCenter = new Vector2(0f, 91f);
            var fanInRoot = new Vector3(0f, -1270f, 0f);
            var centers = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                var pivot = TablePlayAreaLayout.PivotFor(i, circleCenter, Vector2.zero);
                var rot = Quaternion.Euler(0f, 0f, TablePlayAreaLayout.WedgeAngle(i));
                centers[i] = pivot + (Vector2)(rot * fanInRoot);
            }

            Assert.That(centers[0].y, Is.LessThan(-1000f));
            Assert.That(Mathf.Abs(centers[0].x), Is.LessThan(200f));
            Assert.That(centers[1].x, Is.GreaterThan(1000f));
            Assert.That(centers[2].y, Is.GreaterThan(1000f));
            Assert.That(centers[3].x, Is.LessThan(-1000f));
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                    Assert.That(Vector2.Distance(centers[i], centers[j]), Is.GreaterThan(1500f), $"{i} vs {j}");
        }

        [Test]
        public void CircleFit_RecoversAKnownCircle()
        {
            var points = new List<Vector2>();
            var expected = new Vector2(5f, -7f);
            for (int i = 0; i < 24; i++)
            {
                float a = i / 24f * Mathf.PI * 0.8f - 2f;
                points.Add(expected + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 100f);
            }
            Assert.That(TablePlayAreaLayout.TryFitCircle(points, out Vector2 center, out float radius), Is.True);
            Assert.That(center.x, Is.EqualTo(expected.x).Within(0.5f));
            Assert.That(center.y, Is.EqualTo(expected.y).Within(0.5f));
            Assert.That(radius, Is.EqualTo(100f).Within(0.5f));
        }

        [Test]
        public void FitAspect_LetterboxesToTheProjectorShape()
        {
            // Half of a 1841x1036 Game view (the 2-screen preview): too narrow for 16:9 -> bars top and bottom.
            var r = ProjectionMath.FitAspect(new Rect(0f, 0f, 0.5f, 1f), new Vector2(1841f, 1036f), 16f / 9f);
            Assert.That(r.width * 1841f / (r.height * 1036f), Is.EqualTo(16f / 9f).Within(1e-3f));
            Assert.That(r.x, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(r.width, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(r.center.y, Is.EqualTo(0.5f).Within(1e-5f));

            // Too wide -> bars left and right, centred in the viewport.
            r = ProjectionMath.FitAspect(new Rect(0.5f, 0f, 0.5f, 1f), new Vector2(4000f, 1000f), 16f / 9f);
            Assert.That(r.width * 4000f / (r.height * 1000f), Is.EqualTo(16f / 9f).Within(1e-3f));
            Assert.That(r.center.x, Is.EqualTo(0.75f).Within(1e-5f));

            // Already right (real hardware: 3840x1080 window, each half 1920x1080) or aspect 0: unchanged.
            var half = new Rect(0.5f, 0f, 0.5f, 1f);
            Assert.That(ProjectionMath.FitAspect(half, new Vector2(3840f, 1080f), 16f / 9f), Is.EqualTo(half));
            Assert.That(ProjectionMath.FitAspect(half, new Vector2(1000f, 1000f), 0f), Is.EqualTo(half));
        }

        [Test]
        public void SavedChoice_RoundTrips()
        {
            string dir = Path.Combine(Application.temporaryCachePath, "TableSetupTests_" + System.Guid.NewGuid().ToString("N"));
            try
            {
                Assert.That(TableSetups.ReadSavedChoice(dir), Is.Null);
                Assert.That(TableSetups.WriteSavedChoice(dir, TableSetups.TestRig), Is.True);
                Assert.That(TableSetups.ReadSavedChoice(dir), Is.EqualTo("testrig"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        private static bool InFrame(Vector2 p) => p.x >= -1e-4f && p.x <= 1f + 1e-4f && p.y >= -1e-4f && p.y <= 1f + 1e-4f;

        [Test]
        public void PilotLayout_IsTheFlatView()
        {
            var layout = TableSetups.Pilot.CreateDefaultProjectors();
            Assert.That(layout.Count, Is.EqualTo(1));
            var cal = layout[0];
            Assert.That(cal.seamEnabled, Is.False);
            Assert.That(cal.aspect, Is.EqualTo(16f / 10f).Within(1e-5f));
            Assert.That(cal.TryGetTableToProjector(out var h), Is.True);

            // The rig scales the canvas so the table image is exactly the flat view's width: the frame is the full
            // width of the table image, centred, as tall as the projector's shape allows.
            Assert.That(Vector2.Distance(h.Apply(new Vector2(0f, 0.5f - 0.5f / cal.aspect)), Vector2.zero), Is.LessThan(1e-4f));
            Assert.That(Vector2.Distance(h.Apply(new Vector2(1f, 0.5f + 0.5f / cal.aspect)), Vector2.one), Is.LessThan(1e-4f));
            Assert.That(Vector2.Distance(h.Apply(new Vector2(0.5f, 0.5f)), new Vector2(0.5f, 0.5f)), Is.LessThan(1e-4f));
            Assert.That(InFrame(h.Apply(new Vector2(0.5f, 0.1f))), Is.False, "outside the flat view stays out of frame");

            // Undistorted on the projector's 16:10 image.
            Vector2 dx = h.Apply(new Vector2(0.6f, 0.5f)) - h.Apply(new Vector2(0.5f, 0.5f));
            Vector2 dy = h.Apply(new Vector2(0.5f, 0.6f)) - h.Apply(new Vector2(0.5f, 0.5f));
            Assert.That(dx.x * 16f / (dy.y * 10f), Is.EqualTo(1f).Within(1e-3f));
        }

        [Test]
        public void CircleLayout_FourSquareScreensTileIntoOneCircle()
        {
            var layout = TableSetups.Circle.CreateDefaultProjectors();
            Assert.That(layout.Count, Is.EqualTo(4));
            var cells = new Rect[4];
            ProjectorCalibration.CirclePreviewCells(1920f, 1080f, cells);

            for (int i = 0; i < 4; i++)
            {
                Assert.That(layout[i].displayIndex, Is.EqualTo(0), layout[i].name);
                Assert.That(layout[i].aspect, Is.EqualTo(1f).Within(1e-5f), layout[i].name);
                Assert.That(layout[i].seamEnabled, Is.False, layout[i].name);
                Assert.That(layout[i].TryGetTableToProjector(out _), Is.True, layout[i].name);
                float pixelW = cells[i].width * 1920f;
                float pixelH = cells[i].height * 1080f;
                Assert.That(pixelW, Is.EqualTo(pixelH).Within(0.05f), "cell " + i);
            }

            // Neighbouring cells share an edge, and the block is one square centred in the window.
            Assert.That(cells[0].xMax, Is.EqualTo(cells[1].x).Within(1e-5f));
            Assert.That(cells[0].yMax, Is.EqualTo(cells[2].y).Within(1e-5f));
            Assert.That(cells[1].xMax, Is.EqualTo(cells[3].xMax).Within(1e-5f));
            Assert.That(cells[2].yMax, Is.EqualTo(cells[3].yMax).Within(1e-5f));
            Assert.That(cells[0].x, Is.EqualTo(1f - cells[3].xMax).Within(1e-4f));
            Assert.That(cells[0].y, Is.EqualTo(1f - cells[3].yMax).Within(1e-4f));

            // Each quadrant of the circle belongs to one screen.
            Assert.That(PlayAreaLayout.ProjectorFor(new Vector2(0.25f, 0.25f), layout), Is.EqualTo(0));
            Assert.That(PlayAreaLayout.ProjectorFor(new Vector2(0.75f, 0.25f), layout), Is.EqualTo(1));
            Assert.That(PlayAreaLayout.ProjectorFor(new Vector2(0.25f, 0.75f), layout), Is.EqualTo(2));
            Assert.That(PlayAreaLayout.ProjectorFor(new Vector2(0.75f, 0.75f), layout), Is.EqualTo(3));
        }

        [Test]
        public void EverySetupHasAValidPlaceholder()
        {
            foreach (var s in TableSetups.All)
            {
                var file = TableCalibrationFile.CreateDefault(s);
                Assert.That(file.setup, Is.EqualTo(s.Id));
                Assert.That(TableCalibrationFile.TryFromJson(file.ToJson(), out _, out string error), Is.True, $"{s.Id}: {error}");
            }
        }
    }
}
#endif
