using System.Net;
using System.Threading.Channels;
using Dorado.Platform;
using Dorado.Platform.Desktop.Software;
using GitHubZune;

internal sealed class InteractivePreview
{
    private sealed record Frame(int Version, byte[] Pixels);

    private enum Phase { Down, Move, Up }
    private sealed record Touch(Phase Phase, int X, int Y);

    private readonly Channel<Touch> touches = Channel.CreateBounded<Touch>(64);
    private Frame frame;

    internal static async Task Run(Game1 app, SoftwareGraphicsBackend graphics, LiveFeedClient client, int port)
    {
        string origin = $"http://127.0.0.1:{port}";
        var preview = new InteractivePreview();
        using var listener = new HttpListener();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / 30));
        PlatformHost.FrameTime = TimeSpan.FromSeconds(1.0 / 30);
        PlatformHost.Input = ScriptedInputSource.Empty;
        app.Tick();
        uint[] previous = graphics.SnapshotBackbuffer();
        preview.Publish(previous);
        listener.Prefixes.Add(origin + "/");
        listener.Start();
        Task server = preview.Serve(listener, origin, graphics.Width, graphics.Height);
        Console.WriteLine($"Dorado : {origin}/");

        // The finger stays down between events and reports Moved every frame, like the real panel.
        Touch held = null;
        DateTime lastEvent = DateTime.UtcNow;
        int framesRemaining = 0;
        while (!server.IsCompleted && await timer.WaitForNextTickAsync())
        {
            TouchState? state = null;
            if (held == null)
            {
                if (preview.touches.Reader.TryRead(out Touch next) && next.Phase == Phase.Down)
                {
                    held = next;
                    state = TouchState.Pressed;
                }
            }
            else
            {
                state = TouchState.Moved;
                while (preview.touches.Reader.TryPeek(out Touch next))
                {
                    if (next.Phase == Phase.Move)
                    {
                        preview.touches.Reader.TryRead(out held);
                        lastEvent = DateTime.UtcNow;
                        continue;
                    }
                    if (next.Phase == Phase.Up) preview.touches.Reader.TryRead(out next);
                    held = held with { X = next.X, Y = next.Y };
                    state = TouchState.Released;
                    break;
                }
                // Lift a finger whose page went away mid-gesture.
                if (state == TouchState.Moved && DateTime.UtcNow - lastEvent > TimeSpan.FromSeconds(10))
                    state = TouchState.Released;
            }

            if (state is TouchState touchState)
            {
                Touch at = held;
                PlatformHost.Input = new ScriptedInputSource(_ => new InputSnapshot
                {
                    Touches = new[] { new TouchPoint(1, at.X, at.Y, touchState, 1) },
                });
                if (touchState == TouchState.Pressed) lastEvent = DateTime.UtcNow;
                if (touchState == TouchState.Released) held = null;
                framesRemaining = 150;
            }
            else if (framesRemaining == 0 && !client.IsRefreshing) continue;

            app.Tick();
            PlatformHost.Input = ScriptedInputSource.Empty;
            if (framesRemaining > 0) framesRemaining--;
            uint[] pixels = graphics.SnapshotBackbuffer();
            if (previous.AsSpan().SequenceEqual(pixels)) continue;
            preview.Publish(pixels);
            previous = pixels;
        }
        await server;
    }

    private void Publish(uint[] pixels)
    {
        byte[] rgba = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            uint argb = pixels[i];
            rgba[4 * i] = (byte)(argb >> 16);
            rgba[4 * i + 1] = (byte)(argb >> 8);
            rgba[4 * i + 2] = (byte)argb;
            rgba[4 * i + 3] = (byte)(argb >> 24);
        }
        Volatile.Write(ref frame, new Frame((frame?.Version ?? 0) + 1, rgba));
    }

    private async Task Serve(HttpListener listener, string origin, int width, int height)
    {
        using Stream resource = typeof(InteractivePreview).Assembly.GetManifestResourceStream("DoradoViewer.html")
            ?? throw new InvalidOperationException("La page Dorado est introuvable.");
        using var html = new MemoryStream();
        await resource.CopyToAsync(html);
        byte[] page = html.ToArray();

        while (true)
        {
            HttpListenerContext context = await listener.GetContextAsync();
            var request = context.Request;
            try
            {
                using var response = context.Response;
                response.Headers["Cache-Control"] = "no-store";
                response.ContentLength64 = 0;
                switch ((request.HttpMethod, request.Url.AbsolutePath))
                {
                    case ("GET", "/"):
                        response.Headers["Content-Security-Policy"] =
                            "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'";
                        await Send(response, "text/html; charset=utf-8", page);
                        break;
                    case ("GET", "/frame"):
                        Frame current = Volatile.Read(ref frame);
                        if (int.TryParse(request.QueryString["after"], out int version) && version == current.Version)
                        {
                            response.StatusCode = 204;
                            break;
                        }
                        response.Headers["X-Frame-Id"] = current.Version.ToString();
                        await Send(response, "application/octet-stream", current.Pixels);
                        break;
                    case ("POST", "/touch"):
                        Phase? phase = request.QueryString["state"] switch
                        {
                            "down" => Phase.Down, "move" => Phase.Move, "up" => Phase.Up, _ => null,
                        };
                        if (request.Headers["Origin"] != origin)
                            response.StatusCode = 403;
                        else if (phase == null || !int.TryParse(request.QueryString["x"], out int x) ||
                                 !int.TryParse(request.QueryString["y"], out int y) ||
                                 phase == Phase.Down && (x < 0 || x >= width || y < 0 || y >= height))
                            response.StatusCode = 400;
                        else
                        {
                            // A finger dragged off the glass keeps reporting its edge position.
                            var touch = new Touch(phase.Value, Math.Clamp(x, 0, width - 1), Math.Clamp(y, 0, height - 1));
                            response.StatusCode = touches.Writer.TryWrite(touch) ? 204 : 429;
                        }
                        break;
                    default:
                        response.StatusCode = 404;
                        break;
                }
            }
            catch (Exception error) when (error is HttpListenerException or IOException or ObjectDisposedException)
            {
                Console.Error.WriteLine($"Vue Dorado : {error.Message}");
            }
        }
    }

    private static async Task Send(HttpListenerResponse response, string type, byte[] body)
    {
        response.ContentType = type;
        response.ContentLength64 = body.Length;
        await response.OutputStream.WriteAsync(body);
    }
}
