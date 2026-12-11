using System;
using System.Buffers.Binary;
using Godot;

/// <summary>
///   Bakes how much sunlight survives the trip from the top of an atmosphere down to any point inside it, indexed by
///   the altitude of the point and the angle of the sun from its zenith.
/// </summary>
/// <remarks>
///   <para>
///     This is baked on the CPU so that it works with every renderer. The approach is from Bruneton and Neyret,
///     "Precomputed Atmospheric Scattering" (2008), and the mapping from Bruneton's 2017 reimplementation.
///   </para>
/// </remarks>
public static class AtmosphereTransmittanceLut
{
    public const int Width = 256;
    public const int Height = 64;

    private const int IntegrationSteps = 40;
    private const int Channels = 3;
    private const int BytesPerChannel = 2;

    public static Image Bake(AtmosphereConfig atmosphere, Vector3 rayleighScattering, TraceGasConfig traceGases,
        Vector3 ozoneAbsorption)
    {
        float groundRadius = atmosphere.GroundRadius;
        float topRadius = MathF.Max(atmosphere.TopRadius, groundRadius + 1e-3f);
        float scaleHeight = MathF.Max(atmosphere.RayleighScaleHeight, 1e-3f);
        float ozoneCenter = traceGases.OzoneLayerCenter;
        float ozoneHalfWidth = MathF.Max(traceGases.OzoneLayerWidth * 0.5f, 1e-3f);

        float topHorizonDistance = MathF.Sqrt((topRadius - groundRadius) * (topRadius + groundRadius));

        var data = new byte[Width * Height * Channels * BytesPerChannel];

        TaskExecutor.Instance.ParallelFor(0, Height, new BakeRowsBody(data, rayleighScattering, ozoneAbsorption,
            groundRadius, topRadius, scaleHeight, ozoneCenter, ozoneHalfWidth, topHorizonDistance));

        return Image.CreateFromData(Width, Height, false, Image.Format.Rgbh, data);
    }

    private static void WriteChannel(byte[] data, int offset, float opticalDepth)
    {
        BinaryPrimitives.WriteHalfLittleEndian(data.AsSpan(offset), (Half)MathF.Exp(-opticalDepth));
    }

#pragma warning disable S3898 // Never compared
    private readonly struct BakeRowsBody : IParallelForBody
#pragma warning restore S3898
    {
        private readonly byte[] data;
        private readonly Vector3 rayleighScattering;
        private readonly Vector3 ozoneAbsorption;
        private readonly float groundRadius;
        private readonly float topRadius;
        private readonly float scaleHeight;
        private readonly float ozoneCenter;
        private readonly float ozoneHalfWidth;
        private readonly float topHorizonDistance;

        public BakeRowsBody(byte[] data, Vector3 rayleighScattering, Vector3 ozoneAbsorption, float groundRadius,
            float topRadius, float scaleHeight, float ozoneCenter, float ozoneHalfWidth, float topHorizonDistance)
        {
            this.data = data;
            this.rayleighScattering = rayleighScattering;
            this.ozoneAbsorption = ozoneAbsorption;
            this.groundRadius = groundRadius;
            this.topRadius = topRadius;
            this.scaleHeight = scaleHeight;
            this.ozoneCenter = ozoneCenter;
            this.ozoneHalfWidth = ozoneHalfWidth;
            this.topHorizonDistance = topHorizonDistance;
        }

        public void Execute(int fromInclusive, int toExclusive)
        {
            for (int y = fromInclusive; y < toExclusive; ++y)
                BakeRow(y);
        }

        private void BakeRow(int y)
        {
            float pointHorizonDistance = topHorizonDistance * y / (Height - 1);
            float radius = MathF.Sqrt(pointHorizonDistance * pointHorizonDistance + groundRadius * groundRadius);
            float minDistance = topRadius - radius;
            float maxDistance = pointHorizonDistance + topHorizonDistance;

            for (int x = 0; x < Width; ++x)
            {
                float distanceToTop = minDistance + (maxDistance - minDistance) * x / (Width - 1);

                float cosZenith = distanceToTop <= 0.0f ?
                    1.0f :
                    (topHorizonDistance * topHorizonDistance - pointHorizonDistance * pointHorizonDistance -
                        distanceToTop * distanceToTop) / (2.0f * radius * distanceToTop);
                cosZenith = Math.Clamp(cosZenith, -1.0f, 1.0f);

                float stepSize = distanceToTop / IntegrationSteps;
                var opticalDepth = Vector3.Zero;

                for (int i = 0; i < IntegrationSteps; ++i)
                {
                    float distance = stepSize * (i + 0.5f);
                    float altitude = MathF.Sqrt(radius * radius + distance * distance +
                        2.0f * radius * cosZenith * distance) - groundRadius;

                    float rayleighDensity = MathF.Exp(-MathF.Max(altitude, 0.0f) / scaleHeight);
                    float ozoneDensity = MathF.Max(0.0f, 1.0f - MathF.Abs(altitude - ozoneCenter) / ozoneHalfWidth);

                    opticalDepth += (rayleighScattering * rayleighDensity + ozoneAbsorption * ozoneDensity) * stepSize;
                }

                int offset = (y * Width + x) * Channels * BytesPerChannel;
                WriteChannel(data, offset, opticalDepth.X);
                WriteChannel(data, offset + BytesPerChannel, opticalDepth.Y);
                WriteChannel(data, offset + 2 * BytesPerChannel, opticalDepth.Z);
            }
        }
    }
}
