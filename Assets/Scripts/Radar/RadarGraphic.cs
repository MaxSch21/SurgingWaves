using UnityEngine;
using UnityEngine.UI;

namespace SurgingWaves.Radar
{
    /// <summary>Code drawn World Space UI; no textures, extra camera or fish GameObjects.</summary>
    public sealed class RadarGraphic : MaskableGraphic
    {
        public RadarDisplay display;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (display == null || display.settings == null) return;
            RadarSettings s = display.settings;
            Vector2 centre = rectTransform.rect.center;
            float radius = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height) * 0.43f;
            Rect rect = rectTransform.rect;
            Quad(mesh, new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin),
                new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax), s.background);
            for (int ring = 1; ring <= 3; ++ring)
                Ring(mesh, centre, radius * ring / 3f, ring == 3 ? 2f : 1f, ring == 3 ? s.signal : s.grid);
            for (int i = 0; i < 4; ++i)
            {
                Vector2 direction = RadarNavigation.Direction(i * 45f) * radius;
                Line(mesh, centre - direction, centre + direction, 1f, s.grid);
            }
            float sweep = Time.time * s.sweepDegreesPerSecond;
            for (int i = 30; i >= 0; --i)
            {
                Color tint = s.signal; tint.a = (1f - i / 31f) * 0.07f;
                Triangle(mesh, centre, centre + RadarNavigation.Direction(sweep - i) * radius,
                    centre + RadarNavigation.Direction(sweep - i - 1f) * radius, tint);
            }
            Line(mesh, centre, centre + RadarNavigation.Direction(sweep) * radius, 1.5f, s.signal);
            if (display.navigation != null && display.contactManager != null)
            {
                float range = Mathf.Max(1f, s.range);
                foreach (RadarContact contact in display.contactManager.Contacts)
                {
                    if (!contact.Active) continue;
                    Vector2 local = display.navigation.WorldToRadar(contact.Position);
                    if (contact.Type == RadarContactType.Fish)
                    {
                        FishSchool(mesh, s, contact, centre, radius - 7f, range, sweep);
                        continue;
                    }
                    if (local.sqrMagnitude > range * range) continue;
                    float echo = SweepEcho(local, sweep, s.blipFadeDegrees, out float flash);
                    if (echo <= 0.003f) continue;
                    Vector2 point = centre + local / range * (radius - 7f);
                    Color tint = s.monster; tint.a *= echo;
                    float size = 7f * (1f + 0.4f * flash);
                    Vector2 up = Vector2.up * size, right = Vector2.right * size;
                    Line(mesh, point + up, point + right, 2f, tint);
                    Line(mesh, point + right, point - up, 2f, tint);
                    Line(mesh, point - up, point - right, 2f, tint);
                    Line(mesh, point - right, point + up, 2f, tint);
                }
            }
            Triangle(mesh, centre + new Vector2(0f, 14f), centre + new Vector2(-9f, -11f), centre, s.signal);
            Triangle(mesh, centre + new Vector2(0f, 14f), centre, centre + new Vector2(9f, -11f), s.signal);
        }

        /// <summary>
        /// A fish school as a soft area: a faint glow plus dots, strong in the middle and fading outwards.
        /// Dot offsets are in virtual metres, so the school keeps its shape when the boat turns.
        /// </summary>
        private void FishSchool(VertexHelper mesh, RadarSettings s, RadarContact contact, Vector2 centre, float scale, float range, float sweep)
        {
            float schoolRadius = Mathf.Max(0.5f, s.fishSchoolRadius);
            Vector2 local = display.navigation.WorldToRadar(contact.Position);
            if (local.magnitude > range + schoolRadius) return;
            float pixelsPerMetre = scale / range;

            if (local.sqrMagnitude <= range * range)
            {
                Color glow = s.signal; glow.a = 0.18f * SweepEcho(local, sweep, s.blipFadeDegrees, out _);
                if (glow.a > 0.003f) SoftDisc(mesh, centre + local * pixelsPerMetre, schoolRadius * 1.1f * pixelsPerMetre, glow);
            }

            int dots = Mathf.Max(1, s.fishSchoolDots);
            float time = Time.time;
            for (int i = 0; i < dots; ++i)
            {
                // Linear radius distribution clusters the dots towards the centre.
                float t = i == 0 ? 0f : Hash01(contact.Seed, i * 3);
                float angle = Hash01(contact.Seed, i * 3 + 1) * 360f + Mathf.Sin(time * 0.15f + i) * 12f;
                float r = t * schoolRadius * (1f + 0.08f * Mathf.Sin(time * 0.3f + i * 1.7f));
                Vector2 dot = display.navigation.WorldToRadar(contact.Position + RadarNavigation.Direction(angle) * r);
                if (dot.sqrMagnitude > range * range) continue;
                float echo = SweepEcho(dot, sweep, s.blipFadeDegrees, out float flash);
                if (echo <= 0.003f) continue;
                Color tint = s.signal; tint.a = Mathf.Lerp(1f, 0.12f, t) * echo;
                Disc(mesh, centre + dot * pixelsPerMetre, Mathf.Lerp(3.5f, 1.6f, t) * (1f + 0.5f * flash), tint);
            }
        }

        /// <summary>
        /// Radar afterglow: 1 right when the sweep passes the point, fading to 0 after fadeDegrees.
        /// flash is a short extra highlight just behind the sweep line.
        /// </summary>
        private static float SweepEcho(Vector2 radarPosition, float sweep, float fadeDegrees, out float flash)
        {
            float angle = Mathf.Atan2(radarPosition.x, radarPosition.y) * Mathf.Rad2Deg;
            float since = Mathf.Repeat(sweep - angle, 360f);
            flash = Mathf.Clamp01(1f - since / 12f);
            float t = Mathf.Clamp01(1f - since / Mathf.Max(1f, fadeDegrees));
            return t * t; // bright flash, long soft tail
        }

        private static float Hash01(int seed, int index)
        {
            unchecked
            {
                uint h = (uint)seed * 747796405u + (uint)index * 2891336453u;
                h ^= h >> 16; h *= 2246822519u;
                h ^= h >> 13; h *= 3266489917u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        private static void SoftDisc(VertexHelper mesh, Vector2 centre, float radius, Color tint)
        {
            Color edge = tint; edge.a = 0f;
            int index = mesh.currentVertCount;
            mesh.AddVert(centre, tint, Vector2.zero);
            for (int i = 0; i <= 24; ++i)
                mesh.AddVert(centre + RadarNavigation.Direction(i * 15f) * radius, edge, Vector2.zero);
            for (int i = 0; i < 24; ++i)
                mesh.AddTriangle(index, index + 1 + i, index + 2 + i);
        }

        private static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color tint)
        {
            int index = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero); mesh.AddVert(b, tint, Vector2.zero); mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
        }
        private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color tint)
        {
            Triangle(mesh, a, b, c, tint); Triangle(mesh, a, c, d, tint);
        }
        private static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color tint)
        {
            Vector2 delta = (b - a).normalized;
            Vector2 side = new Vector2(-delta.y, delta.x) * width * 0.5f;
            Quad(mesh, a - side, b - side, b + side, a + side, tint);
        }
        private static void Ring(VertexHelper mesh, Vector2 centre, float radius, float width, Color tint)
        {
            for (int i = 0; i < 96; ++i)
                Line(mesh, centre + RadarNavigation.Direction(i * 3.75f) * radius,
                    centre + RadarNavigation.Direction((i + 1) * 3.75f) * radius, width, tint);
        }
        private static void Disc(VertexHelper mesh, Vector2 centre, float radius, Color tint)
        {
            for (int i = 0; i < 12; ++i)
                Triangle(mesh, centre, centre + RadarNavigation.Direction(i * 30f) * radius,
                    centre + RadarNavigation.Direction((i + 1) * 30f) * radius, tint);
        }
    }
}
