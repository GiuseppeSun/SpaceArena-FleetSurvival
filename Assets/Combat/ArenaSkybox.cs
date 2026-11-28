using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FleetSurvival.Combat
{
    internal sealed class ArenaSkybox : IDisposable
    {
        private const int Side = 512;
        private readonly Cubemap stars = new(Side, TextureFormat.RGBA32, true) { name = "Arena star field" };
        private readonly Material material;

        internal ArenaSkybox(Shader shader)
        {
            var random = new System.Random(10891);
            var pixels = new Color[Side * Side];
            for (int face = 0; face < 6; face++)
            {
                Array.Fill(pixels, (Color)new Color32(3, 5, 10, 255));
                for (int i = 0; i < 58; i++)
                {
                    int x = random.Next(1, Side - 1);
                    int y = random.Next(1, Side - 1);
                    int intensity = random.Next(53, 133);
                    pixels[y * Side + x] = Star(intensity);
                    if (intensity > 120)
                    {
                        pixels[y * Side + x - 1] = Star(intensity / 3);
                        pixels[y * Side + x + 1] = Star(intensity / 3);
                        pixels[(y - 1) * Side + x] = Star(intensity / 3);
                        pixels[(y + 1) * Side + x] = Star(intensity / 3);
                    }
                }
                stars.SetPixels(pixels, (CubemapFace)face);
            }
            stars.Apply(true, true);
            material = new Material(shader);
            material.SetTexture("_Stars", stars);
        }

        private static Color32 Star(int intensity) =>
            new((byte)intensity, (byte)(intensity + 5), (byte)(intensity + 14), 255);

        internal void Attach(Camera camera)
        {
            camera.gameObject.AddComponent<Skybox>().material = material;
            camera.clearFlags = CameraClearFlags.Skybox;
        }

        public void Dispose()
        {
            Object.Destroy(material);
            Object.Destroy(stars);
        }
    }
}
