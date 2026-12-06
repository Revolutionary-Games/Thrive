shader_type spatial;
render_mode blend_mix;
render_mode unshaded;

// B-Spline uses linear filtering and UVOffset wraps around the plane
uniform sampler2D densities : filter_linear, repeat_enable;
uniform sampler2D noise;

uniform vec4 colour1 : source_color = vec4(0, 0, 0, 0);
uniform vec4 colour2 : source_color = vec4(0, 0, 0, 0);
uniform vec4 colour3 : source_color = vec4(0, 0, 0, 0);
uniform vec4 colour4 : source_color = vec4(0, 0, 0, 0);

uniform vec2 UVOffset = vec2(0, 0);

// This must evenly divide into 1 or tiling will break
uniform float NoiseScale = 14;

uniform float BrightnessMultiplier = 1.0;
uniform float CLOUD_SPEED = 0.013;

uniform bool UseCubicBSpline;

// Setting this too low makes the clouds invisible
const float CLOUD_DISSIPATION = 0.7;
const float DENSITY_MULTIPLIER = 0.95;

// Should be the same as its counterpart in CompoundCloudPlane.cs
const float CLOUD_MAX_INTENSITY_SHOWN = 1000.f;

float getIntensity(float value)
{
    return min(DENSITY_MULTIPLIER * atan(0.006f * CLOUD_MAX_INTENSITY_SHOWN * value), 1.0f) * BrightnessMultiplier;
}

// Cubic B-Spline is used for 4 bilinear tap lookups, which reduces the blocky edges of clouds
// TODO: Consider LUT version from Fast Third-Order Texture Filtering, GPU Gems 2 ch. 20
vec4 sampleDensitiesBSpline(vec2 uv) {
    vec2 texSize = vec2(textureSize(densities, 0));
    vec2 invTexSize = 1.0 / texSize;

    vec2 st = uv * texSize - 0.5;
    vec2 baseTexel = floor(st);
    vec2 f = st - baseTexel;

    vec2 f2 = f * f;
    vec2 f3 = f2 * f;

    // Weights for the 4 nearest Cubic B-Spline texels
    vec2 w0 = (-f3 + 3.0 * f2 - 3.0 * f + 1.0) * (1.0 / 6.0);
    vec2 w1 = (3.0 * f3 - 6.0 * f2 + 4.0) * (1.0 / 6.0);
    vec2 w2 = (-3.0 * f3 + 3.0 * f2 + 3.0 * f + 1.0) * (1.0 / 6.0);
    vec2 w3 = f3 * (1.0 / 6.0);

    // Pairs of texels combined into bilinear tap
    vec2 g0 = w0 + w1;
    vec2 g1 = w2 + w3;
    vec2 p0 = (baseTexel - 0.5 + w1/g0) * invTexSize;
    vec2 p1 = (baseTexel + 1.5 + w3/g1) * invTexSize;

    return g0.y * (g0.x * textureLod(densities, p0, 0.0) +
                   g1.x * textureLod(densities, vec2(p1.x, p0.y), 0.0)) +
           g1.y * (g0.x * textureLod(densities, vec2(p0.x, p1.y), 0.0) +
                   g1.x * textureLod(densities, p1, 0.0));
}

void fragment() {
    vec2 scaledUV = UV + UVOffset;
    vec2 noiseUV = scaledUV * NoiseScale;
    
    vec4 concentrations = vec4(0.0f);
    
    if (UseCubicBSpline)
    {
        // New Cubic B-Spline Sampling
        concentrations = sampleDensitiesBSpline(scaledUV);
    }
    else
    {
        // Old, Cheap Sampling
        concentrations = texture(densities, scaledUV);
    }

    // Calculates the intensities for each color channel containing the concentrations
    float cloud1 = getIntensity(concentrations.r) *
        texture(noise, noiseUV + vec2(TIME * CLOUD_SPEED, 0)).r *
        texture(noise, noiseUV + vec2(0.5, TIME * CLOUD_SPEED)).r * CLOUD_DISSIPATION;

    float cloud2 = getIntensity(concentrations.g) *
        texture(noise, noiseUV + vec2(TIME * CLOUD_SPEED, 0) + 0.2).r *
        texture(noise, noiseUV + vec2(0.5, TIME * CLOUD_SPEED) + 0.2).r * CLOUD_DISSIPATION;

    float cloud3 = getIntensity(concentrations.b) *
        texture(noise, noiseUV + vec2(TIME * CLOUD_SPEED, 0) + 0.4).r *
        texture(noise, noiseUV + vec2(0.5, TIME * CLOUD_SPEED) + 0.4).r * CLOUD_DISSIPATION;

    float cloud4 = getIntensity(concentrations.a) *
        texture(noise, noiseUV + vec2(TIME * CLOUD_SPEED, 0) + 0.6).r *
        texture(noise, noiseUV + vec2(0.5, TIME * CLOUD_SPEED) + 0.6).r * CLOUD_DISSIPATION;

    // Sum everything and we also ensure that even the clouds with the lowest amount of compounds get some colour too
    vec4 colour = colour1 * cloud1 +
                  colour2 * cloud2 +
                  colour3 * cloud3 +
                  colour4 * cloud4;

    float adjustedAlpha = min(cloud1 + cloud2 + cloud3 + cloud4, 1.0) *
        clamp(min(cloud1 + cloud2 + cloud3 + cloud4, 1.0) * 0.5, 0.5, 0.9);

    ALPHA = adjustedAlpha;
    ALBEDO = colour.rgb;
}
