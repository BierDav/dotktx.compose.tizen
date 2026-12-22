using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using DotKtX.Compose.Tizen.Host;

/// <summary>A GLES 3 context of Mesa's without a screen, and a framebuffer like the one a GLView has: colour and stencil.</summary>
internal sealed unsafe class HeadlessGl
{
    private const string Egl = "libEGL.so.1", Gles = "libGLESv2.so.2";
    [DllImport(Egl)] private static extern IntPtr eglGetPlatformDisplay(int platform, IntPtr native, IntPtr attributes);
    [DllImport(Egl)] private static extern int eglInitialize(IntPtr display, int* major, int* minor);
    [DllImport(Egl)] private static extern int eglChooseConfig(IntPtr display, int* attributes, IntPtr* configs, int size, int* count);
    [DllImport(Egl)] private static extern int eglBindAPI(int api);
    [DllImport(Egl)] private static extern IntPtr eglCreateContext(IntPtr display, IntPtr config, IntPtr share, int* attributes);
    [DllImport(Egl)] private static extern int eglDestroyContext(IntPtr display, IntPtr context);
    [DllImport(Egl)] private static extern int eglMakeCurrent(IntPtr display, IntPtr draw, IntPtr read, IntPtr context);
    [DllImport(Egl)] private static extern int eglGetError();
    [DllImport(Gles)] private static extern IntPtr glGetString(int name);
    [DllImport(Gles)] private static extern int glGetError();
    [DllImport(Gles)] private static extern void glFinish();
    [DllImport(Gles)] private static extern void glGenFramebuffers(int n, int* names);
    [DllImport(Gles)] private static extern void glGenRenderbuffers(int n, int* names);
    [DllImport(Gles)] private static extern void glBindFramebuffer(int target, int name);
    [DllImport(Gles)] private static extern void glBindRenderbuffer(int target, int name);
    [DllImport(Gles)] private static extern void glRenderbufferStorage(int target, int format, int width, int height);
    [DllImport(Gles)] private static extern void glFramebufferRenderbuffer(int target, int attachment, int kind, int name);
    [DllImport(Gles)] private static extern int glCheckFramebufferStatus(int target);
    [DllImport(Gles)] private static extern void glReadPixels(int x, int y, int w, int h, int format, int type, void* pixels);
    [DllImport(Gles)] private static extern void glClearColor(float r, float g, float b, float a);
    [DllImport(Gles)] private static extern void glClear(int mask);
    [DllImport(Gles)] private static extern void glEnable(int what);
    [DllImport(Gles)] private static extern void glDisable(int what);
    [DllImport(Gles)] private static extern void glScissor(int x, int y, int w, int h);
    [DllImport(Gles)] private static extern void glViewport(int x, int y, int w, int h);
    [DllImport(Gles)] private static extern void glColorMask(byte r, byte g, byte b, byte a);
    [DllImport(Gles)] private static extern void glCullFace(int mode);
    [DllImport(Gles)] private static extern void glBlendFunc(int source, int destination);
    [DllImport(Gles)] private static extern void glUseProgram(int program);
    [DllImport(Gles)] private static extern void glBindTexture(int target, int name);
    [DllImport(Gles)] private static extern void glActiveTexture(int unit);
    [DllImport(Gles)] private static extern void glBindVertexArray(int name);
    [DllImport(Gles)] private static extern void glBindBuffer(int target, int name);
    [DllImport(Gles)] private static extern void glPixelStorei(int name, int value);
    [DllImport(Gles)] private static extern byte glIsTexture(int name);
    [DllImport(Gles)] private static extern byte glIsBuffer(int name);
    [DllImport(Gles)] private static extern byte glIsFramebuffer(int name);
    [DllImport(Gles)] private static extern byte glIsRenderbuffer(int name);
    [DllImport(Gles)] private static extern byte glIsProgram(int name);

    private const int Framebuffer = 0x8D40, Renderbuffer = 0x8D41;
    private static IntPtr _display, _config;
    private readonly IntPtr _context;
    private readonly int _other;

    public HeadlessGl()
    {
        if (_display == IntPtr.Zero)
        {
            const int surfacelessMesa = 0x31DD;
            _display = eglGetPlatformDisplay(surfacelessMesa, IntPtr.Zero, IntPtr.Zero);
            int* wanted = stackalloc int[] { 0x3040, 0x40, 0x3033, 1, 0x3038 }; // renderable: ES3; surface: pbuffer
            IntPtr config;
            int count = 0;
            if (eglInitialize(_display, null, null) == 0 || eglChooseConfig(_display, wanted, &config, 1, &count) == 0 || count == 0) throw new InvalidOperationException($"no EGL display or config, error 0x{eglGetError():x}");
            _config = config;
        }
        eglBindAPI(0x30A0);
        int* version = stackalloc int[] { 0x3098, 3, 0x3038 };
        _context = eglCreateContext(_display, _config, IntPtr.Zero, version);
        MakeCurrent();
        _other = MakeFramebuffer(16, 16);
    }

    public string Version => Marshal.PtrToStringAnsi(glGetString(0x1F02)) + ", " + Marshal.PtrToStringAnsi(glGetString(0x1F01));

    public void MakeCurrent()
    {
        if (_context == IntPtr.Zero || eglMakeCurrent(_display, IntPtr.Zero, IntPtr.Zero, _context) == 0) throw new InvalidOperationException($"no context, EGL error 0x{eglGetError():x}");
    }

    public static void MakeNoneCurrent() => eglMakeCurrent(_display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

    public void Destroy()
    {
        MakeNoneCurrent();
        eglDestroyContext(_display, _context);
    }

    public int MakeFramebuffer(int width, int height)
    {
        int name, color, stencil;
        glGenFramebuffers(1, &name);
        glGenRenderbuffers(1, &color);
        glGenRenderbuffers(1, &stencil);
        glBindRenderbuffer(Renderbuffer, color);
        glRenderbufferStorage(Renderbuffer, 0x8058, width, height); // RGBA8
        glBindRenderbuffer(Renderbuffer, stencil);
        glRenderbufferStorage(Renderbuffer, 0x88F0, width, height); // DEPTH24_STENCIL8
        glBindFramebuffer(Framebuffer, name);
        glFramebufferRenderbuffer(Framebuffer, 0x8CE0, Renderbuffer, color);
        glFramebufferRenderbuffer(Framebuffer, 0x821A, Renderbuffer, stencil);
        if (glCheckFramebufferStatus(Framebuffer) != 0x8CD5) throw new InvalidOperationException("the test's framebuffer is incomplete");
        return name;
    }

    public static GlContextInfo Info(int framebuffer, int width, int height) =>
        new(IntPtr.Zero, IntPtr.Zero, (uint)framebuffer, width, height, NativeLibrary.GetExport(NativeLibrary.Load(Egl), "eglGetProcAddress"));

    /// <summary>What another user of the context may leave behind. A scene must not depend on any of it.</summary>
    public void Disturb(int framebuffer)
    {
        glBindFramebuffer(Framebuffer, _other);
        glClearColor(1, 0, 1, 1);
        glClear(0x4000);
        glUseProgram(0);
        glBindVertexArray(0);
        glBindBuffer(0x8892, 0);
        glActiveTexture(0x84C3);
        glBindTexture(0x0DE1, 0);
        glPixelStorei(0x0CF5, 8);
        glEnable(0x0C11); // scissor
        glScissor(0, 0, 1, 1);
        glViewport(0, 0, 3, 3);
        glEnable(0x0B44); // cull
        glCullFace(0x0408);
        glEnable(0x0B71); // depth
        glEnable(0x0B90); // stencil
        glEnable(0x0BE2); // blend
        glBlendFunc(0, 0);
        glColorMask(0, 1, 0, 0);
        glBindFramebuffer(Framebuffer, framebuffer); // the ABI promises this much
    }

    public static void Finish() => glFinish();

    public static int Error() => glGetError();

    public static byte[] Read(int framebuffer, int width, int height)
    {
        glBindFramebuffer(Framebuffer, framebuffer);
        glPixelStorei(0x0D05, 1);
        var pixels = new byte[width * height * 4];
        fixed (byte* p = pixels) glReadPixels(0, 0, width, height, 0x1908, 0x1401, p);
        return pixels;
    }

    public static string Objects()
    {
        int textures = 0, buffers = 0, framebuffers = 0, renderbuffers = 0, programs = 0;
        for (var i = 1; i < 4000; i++)
        {
            textures += glIsTexture(i);
            buffers += glIsBuffer(i);
            framebuffers += glIsFramebuffer(i);
            renderbuffers += glIsRenderbuffer(i);
            programs += glIsProgram(i);
        }
        glGetError();
        return $"textures {textures}, buffers {buffers}, framebuffers {framebuffers}, renderbuffers {renderbuffers}, programs {programs}";
    }

    public static void SavePng(string file, byte[] pixels, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            for (var y = height - 1; y >= 0; y--)
            {
                z.WriteByte(0);
                z.Write(pixels, y * width * 4, width * 4);
            }
        using var png = File.Create(file);
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 });
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        Chunk("IHDR", header);
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", Array.Empty<byte>());

        void Chunk(string name, byte[] data)
        {
            var chunk = new byte[data.Length + 4];
            System.Text.Encoding.ASCII.GetBytes(name, 0, 4, chunk, 0);
            data.CopyTo(chunk, 4);
            Write((uint)data.Length);
            png.Write(chunk);
            var crc = uint.MaxValue;
            foreach (var b in chunk)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            Write(~crc);
        }

        void Write(uint value) => png.Write(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
    }
}
