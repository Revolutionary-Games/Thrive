using System;
using System.Collections.Generic;
using Godot;
using ThriveScriptsShared;

public class ShaderVariantCompiler
{
    private static ShaderVariantCompiler? instance;

    private Dictionary<string, Shader?[]> variants = new();

    public static ShaderVariantCompiler Instance
    {
        get
        {
            instance ??= new ShaderVariantCompiler();
            return instance;
        }
    }

    public Shader GetOrCreateShaderVariant(Shader defaultShader, string shaderName, Settings.ShaderQualityEnum quality)
    {
        int qualityId = (int)quality;
        int variantCount = Enum.GetValues(typeof(Settings.ShaderQualityEnum)).Length;

        if (variants.TryGetValue(shaderName, out var shaders))
        {
            if (shaders[qualityId] != null)
            {
                return shaders[qualityId]!;
            }
        }
        else
        {
            variants.Add(shaderName, new Shader?[variantCount]);
        }

        var newShader = new Shader();
        newShader.CopyFromResource(defaultShader);
        newShader.Code = $"#define SHADER_QUALITY {qualityId}\n" + newShader.Code;

        variants[shaderName] = new Shader?[variantCount];
        variants[shaderName][qualityId] = newShader;

        return newShader;
    }
}
