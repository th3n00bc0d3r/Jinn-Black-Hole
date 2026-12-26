using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace BlackHole;

/// <summary>Values shared by the background and overlay shaders. Order matches registers c0 to c7.</summary>
public readonly record struct HoleState(double Time, double Suck, double Hole, double Glow, double Flash, double Twist, double Light);

public sealed class BlackHoleEffect : ShaderEffect
{
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(BlackHoleEffect), 0);

    private static readonly DependencyProperty[] Constants =
        new[] { "Time", "Aspect", "Suck", "Hole", "Glow", "Flash", "Twist", "Light" }
            .Select((name, register) => DependencyProperty.Register(name, typeof(double), typeof(BlackHoleEffect),
                new UIPropertyMetadata(0.0, PixelShaderConstantCallback(register)))).ToArray();

    public BlackHoleEffect(byte[] shader, double aspect)
    {
        var pixelShader = new PixelShader { ShaderRenderMode = ShaderRenderMode.HardwareOnly };
        pixelShader.SetStreamSource(new MemoryStream(shader));
        PixelShader = pixelShader;
        UpdateShaderValue(InputProperty);
        foreach (DependencyProperty constant in Constants) UpdateShaderValue(constant);
        SetValue(Constants[1], aspect);
        Update(new HoleState(0, 0, 0, 0, 0, 0, 1));
    }

    public void Update(HoleState s)
    {
        SetValue(Constants[0], s.Time);
        SetValue(Constants[2], s.Suck);
        SetValue(Constants[3], s.Hole);
        SetValue(Constants[4], s.Glow);
        SetValue(Constants[5], s.Flash);
        SetValue(Constants[6], s.Twist);
        SetValue(Constants[7], s.Light);
    }

    /// <summary>Compiles one shader with the compiler that ships with Windows.</summary>
    public static byte[] Compile(string entry)
    {
        using Stream stream = typeof(BlackHoleEffect).Assembly.GetManifestResourceStream("BlackHole.hlsl")!;
        using var reader = new StreamReader(stream);
        byte[] source = Encoding.ASCII.GetBytes(reader.ReadToEnd());
        int result = D3DCompile(source, source.Length, null, IntPtr.Zero, IntPtr.Zero, entry, "ps_3_0", 0, 0, out IBlob? code, out IBlob? errors);
        if (result < 0 || code == null)
            throw new InvalidOperationException(errors == null ? $"Shader error 0x{result:X8}" : Marshal.PtrToStringAnsi(errors.GetBufferPointer()));
        byte[] bytes = new byte[(int)code.GetBufferSize()];
        Marshal.Copy(code.GetBufferPointer(), bytes, 0, bytes.Length);
        return bytes;
    }

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] IntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte[] source, nint length, string? name, IntPtr defines, IntPtr include,
        string entry, string target, uint flags1, uint flags2, out IBlob? code, out IBlob? errors);
}
