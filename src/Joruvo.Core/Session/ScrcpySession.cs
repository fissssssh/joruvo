using System.Net;
using System.Net.Sockets;
using System.Text;
using Joruvo.Core.Adb;
using Joruvo.Core.Media;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Session;

/// <summary>
/// A connected scrcpy session: adb tunnel, server process, video/audio readers and the
/// bidirectional control channel.
/// </summary>
public sealed class ScrcpySession : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TcpClient? _videoClient;
    private readonly TcpClient? _audioClient;
    private readonly TcpClient? _controlClient;
    private readonly Stream? _videoStream;
    private readonly Stream? _audioStream;
    private readonly int _port;
    private readonly bool _tunnelForward;
    private readonly Stream? _videoRecording;
    private CancellationTokenSource? _pumpCts;
    private Task? _videoPumpTask;
    private Task? _audioPumpTask;
    private int _disposed;

    private ScrcpySession(
        string serial,
        ScrcpyServerOptions options,
        AdbClient adb,
        string deviceName,
        int port,
        bool tunnelForward,
        TcpClient? videoClient,
        TcpClient? audioClient,
        TcpClient? controlClient,
        Stream? videoRecording,
        ScrcpyServerProcess? server)
    {
        Serial = serial;
        Options = options;
        Adb = adb;
        DeviceName = deviceName;
        _port = port;
        _tunnelForward = tunnelForward;
        _videoClient = videoClient;
        _audioClient = audioClient;
        _controlClient = controlClient;
        _videoRecording = videoRecording;

        if (videoClient is not null)
        {
            var raw = videoClient.GetStream();
            if (videoRecording is not null)
            {
                RecordingFile.WriteHeader(videoRecording);
                _videoStream = new RecordingVideoStream(
                    raw,
                    videoRecording,
                    leaveInnerOpen: true,
                    leaveRecordingOpen: true);
            }
            else
            {
                _videoStream = raw;
            }
        }

        _audioStream = audioClient?.GetStream();
        Server = server;

        if (_videoStream is not null)
        {
            Video = new VideoStreamReader(_videoStream);
        }

        if (_audioStream is not null)
        {
            Audio = new AudioStreamReader(_audioStream);
        }

        if (controlClient is not null)
        {
            Control = new ControlChannel(controlClient);
            Control.Faulted += OnControlFaulted;
            Control.DeviceMessageReceived += message => DeviceMessageReceived?.Invoke(message);
        }

        if (server is not null)
        {
            server.Exited += OnServerExited;
        }
    }

    public string Serial { get; }

    public ScrcpyServerOptions Options { get; }

    public AdbClient Adb { get; }

    public string DeviceName { get; private set; }

    public VideoStreamReader? Video { get; private set; }

    public AudioStreamReader? Audio { get; private set; }

    public ControlChannel? Control { get; }

    public ScrcpyServerProcess? Server { get; }

    public VideoPump? VideoPump { get; private set; }

    public AudioPump? AudioPump { get; private set; }

    public VideoSession? CurrentVideoSession => VideoPump?.Session ?? Video?.Session;

    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public event Action<VideoSession>? VideoSessionChanged;

    public event Action<DeviceMessage>? DeviceMessageReceived;

    public event Action<Exception>? Faulted;

    public event Action<string>? Log;

    public static async Task<ScrcpySession> ConnectAsync(
        string serial,
        ScrcpyServerOptions options,
        Action<string>? log = null,
        CancellationToken cancellationToken = default,
        Stream? videoRecording = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Video && !options.Audio && !options.Control)
        {
            throw new ArgumentException("At least one of video/audio/control must be enabled.", nameof(options));
        }

        if (videoRecording is not null && !options.Video)
        {
            throw new ArgumentException("Recording requires the video stream.", nameof(videoRecording));
        }

        if (videoRecording is not null && !videoRecording.CanWrite)
        {
            throw new ArgumentException("The recording stream must be writable.", nameof(videoRecording));
        }

        var adb = new AdbClient(options.AdbPath, options.AdbServerPort);
        log?.Invoke($"adbd: {adb.AdbPath}");
        await adb.StartServerAsync(cancellationToken).ConfigureAwait(false);

        var jarPath = ScrcpyPaths.FindServerJar(options.ServerJarPath);
        log?.Invoke($"push: {jarPath} -> {options.DeviceServerPath}");
        await adb.PushAsync(serial, jarPath, options.DeviceServerPath, cancellationToken).ConfigureAwait(false);

        var port = FindFreePort(options.Port);
        log?.Invoke($"tunnel port: {port}, socket: {options.SocketName}");

        if (options.TunnelForward)
        {
            return await ConnectForwardAsync(serial, options, adb, port, log, cancellationToken, videoRecording)
                .ConfigureAwait(false);
        }

        try
        {
            return await ConnectReverseAsync(serial, options, adb, port, log, cancellationToken, videoRecording)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Some adb/device combinations do not support `adb reverse`; fall back to forward.
            log?.Invoke($"reverse tunnel failed: {ex.Message}; retrying with adb forward.");
            return await ConnectForwardAsync(serial, options, adb, port, log, cancellationToken, videoRecording)
                .ConfigureAwait(false);
        }
    }

    private static async Task<ScrcpySession> ConnectReverseAsync(
        string serial,
        ScrcpyServerOptions options,
        AdbClient adb,
        int port,
        Action<string>? log,
        CancellationToken cancellationToken,
        Stream? videoRecording)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start(4);

        ScrcpyServerProcess? server = null;
        TcpClient? video = null;
        TcpClient? audio = null;
        TcpClient? control = null;

        try
        {
            await adb.ReverseAsync(serial, port, options.SocketName, cancellationToken).ConfigureAwait(false);
            server = ScrcpyServerProcess.Start(adb, serial, options, tunnelForward: false);

            var timeout = TimeSpan.FromSeconds(20);
            if (options.Video)
            {
                video = await AcceptAsync(listener, timeout, cancellationToken).ConfigureAwait(false);
            }

            if (options.Audio)
            {
                audio = await AcceptAsync(listener, timeout, cancellationToken).ConfigureAwait(false);
            }

            if (options.Control)
            {
                control = await AcceptAsync(listener, timeout, cancellationToken).ConfigureAwait(false);
            }

            var first = video ?? audio ?? control
                ?? throw new ScrcpyProtocolException("No socket was accepted.");

            var name = await ReadDeviceNameAsync(first.GetStream(), cancellationToken).ConfigureAwait(false);
            log?.Invoke($"device: {name}");

            await adb.RemoveReverseAsync(serial, options.SocketName, cancellationToken).ConfigureAwait(false);
            listener.Stop();

            var session = new ScrcpySession(
                serial, options, adb, name, port, tunnelForward: false, video, audio, control, videoRecording, server);
            session.AttachLog(log);
            await session.InitializeCodecsAsync(cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            video?.Dispose();
            audio?.Dispose();
            control?.Dispose();
            listener.Stop();
            if (server is not null)
            {
                await server.DisposeAsync().ConfigureAwait(false);
            }

            try
            {
                await adb.RemoveReverseAsync(serial, options.SocketName, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }

            throw;
        }
    }

    private static async Task<ScrcpySession> ConnectForwardAsync(
        string serial,
        ScrcpyServerOptions options,
        AdbClient adb,
        int port,
        Action<string>? log,
        CancellationToken cancellationToken,
        Stream? videoRecording)
    {
        ScrcpyServerProcess? server = null;
        TcpClient? first = null;
        TcpClient? audio = null;
        TcpClient? control = null;

        try
        {
            await adb.ForwardAsync(serial, port, options.SocketName, cancellationToken).ConfigureAwait(false);
            server = ScrcpyServerProcess.Start(adb, serial, options, tunnelForward: true);

            var timeout = TimeSpan.FromSeconds(20);
            first = await ConnectWithRetryAsync(port, timeout, cancellationToken).ConfigureAwait(false);
            await ReadDummyByteAsync(first.GetStream(), cancellationToken).ConfigureAwait(false);

            if (options.Audio)
            {
                audio = options.Video
                    ? await ConnectWithRetryAsync(port, timeout, cancellationToken).ConfigureAwait(false)
                    : first;
            }

            if (options.Control)
            {
                control = !options.Video && !options.Audio
                    ? first
                    : await ConnectWithRetryAsync(port, timeout, cancellationToken).ConfigureAwait(false);
            }

            var name = await ReadDeviceNameAsync(first.GetStream(), cancellationToken).ConfigureAwait(false);
            log?.Invoke($"device: {name}");

            await adb.RemoveForwardAsync(serial, port, cancellationToken).ConfigureAwait(false);

            var video = options.Video ? first : null;
            var session = new ScrcpySession(
                serial, options, adb, name, port, tunnelForward: true, video, audio, control, videoRecording, server);
            session.AttachLog(log);
            await session.InitializeCodecsAsync(cancellationToken).ConfigureAwait(false);
            return session;
        }
        catch
        {
            first?.Dispose();
            audio?.Dispose();
            control?.Dispose();
            if (server is not null)
            {
                await server.DisposeAsync().ConfigureAwait(false);
            }

            try
            {
                await adb.RemoveForwardAsync(serial, port, CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }

            throw;
        }
    }

    private async Task InitializeCodecsAsync(CancellationToken cancellationToken)
    {
        if (Video is not null)
        {
            var codec = await Video.ReadCodecAsync(cancellationToken).ConfigureAwait(false);
            Log?.Invoke($"video codec: {CodecIds.Name(codec)}");
        }

        if (Audio is not null)
        {
            try
            {
                var codec = await Audio.ReadCodecAsync(cancellationToken).ConfigureAwait(false);
                Log?.Invoke($"audio codec: {CodecIds.Name(codec)}");
            }
            catch (ScrcpyStreamDisabledException ex) when (ex.Code == 0)
            {
                Log?.Invoke("audio disabled by the device (continuing with video only).");
                Audio = null;
                _audioClient?.Dispose();
            }
        }
    }

    private void AttachLog(Action<string>? log)
    {
        if (log is not null)
        {
            Log += log;
        }

        if (Server is not null)
        {
            Server.LogLine += line => Log?.Invoke(line);
        }
    }

    /// <summary>Start draining video/audio. Call after subscribing to <see cref="VideoSessionChanged"/>.</summary>
    public void StartPumps(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (VideoPump is not null || AudioPump is not null)
        {
            throw new InvalidOperationException("Pumps are already running.");
        }

        _pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = _pumpCts.Token;

        if (Video is not null)
        {
            VideoPump = new VideoPump(Video);
            VideoPump.SessionChanged += session => VideoSessionChanged?.Invoke(session);
            _videoPumpTask = Task.Run(async () =>
            {
                try
                {
                    await VideoPump.RunAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Faulted?.Invoke(ex);
                }
            }, CancellationToken.None);
        }

        if (Audio is not null)
        {
            AudioPump = new AudioPump(Audio);
            _audioPumpTask = Task.Run(async () =>
            {
                try
                {
                    await AudioPump.RunAsync(token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Faulted?.Invoke(ex);
                }
            }, CancellationToken.None);
        }
    }

    public async Task<VideoSession> WaitForVideoSessionAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (CurrentVideoSession is { } current)
        {
            return current;
        }

        if (VideoPump is null)
        {
            throw new InvalidOperationException("Video pumps are not running.");
        }

        var completion = new TaskCompletionSource<VideoSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(VideoSession session) => completion.TrySetResult(session);

        VideoSessionChanged += Handler;
        try
        {
            // Close the race where a session arrived between the check above and the subscription.
            if (CurrentVideoSession is { } arrived)
            {
                completion.TrySetResult(arrived);
            }

            return await completion.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            VideoSessionChanged -= Handler;
        }
    }

    private void OnControlFaulted(Exception exception)
    {
        if (!IsDisposed)
        {
            Faulted?.Invoke(exception);
        }
    }

    private void OnServerExited(int exitCode)
    {
        if (!IsDisposed)
        {
            Log?.Invoke($"server exited with code {exitCode}.");
        }
    }

    private static async Task<TcpClient> AcceptAsync(
        TcpListener listener,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            var client = await listener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
            ConfigureClient(client);
            return client;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out waiting for the scrcpy server to connect.");
        }
    }

    private static async Task<TcpClient> ConnectWithRetryAsync(
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        Exception? lastError = null;

        while (DateTime.UtcNow < deadline)
        {
            var client = new TcpClient();
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
                ConfigureClient(client);
                return client;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                lastError = ex;
                client.Dispose();
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("Timed out connecting to the scrcpy server.", lastError);
    }

    private static void ConfigureClient(TcpClient client)
    {
        client.NoDelay = true;
        client.ReceiveBufferSize = 4 * 1024 * 1024;
    }

    private static async Task ReadDummyByteAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        if (!await StreamUtil.ReadExactOrEofAsync(stream, buffer, cancellationToken).ConfigureAwait(false))
        {
            throw new EndOfStreamException("The server closed the dummy-byte connection.");
        }
    }

    private static async Task<string> ReadDeviceNameAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[ScrcpyProtocol.DeviceNameFieldLength];
        await StreamUtil.ReadExactAsync(stream, buffer, cancellationToken).ConfigureAwait(false);
        var name = Encoding.UTF8.GetString(buffer).TrimEnd('\0').Trim();
        return string.IsNullOrEmpty(name) ? "Android device" : name;
    }

    private static int FindFreePort(int startPort)
    {
        for (var port = Math.Max(1, startPort); port <= ScrcpyProtocol.MaxPort; port++)
        {
            TcpListener? listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
                // Port busy, try the next one.
            }
            finally
            {
                listener?.Stop();
            }
        }

        throw new IOException($"No free TCP port in [{startPort}, {ScrcpyProtocol.MaxPort}].");
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _lifetime.Cancel();

        if (Control is not null)
        {
            await Control.DisposeAsync().ConfigureAwait(false);
        }

        _videoStream?.Dispose();
        _audioStream?.Dispose();
        _videoClient?.Dispose();
        _audioClient?.Dispose();
        _controlClient?.Dispose();

        if (Server is not null)
        {
            await Server.DisposeAsync().ConfigureAwait(false);
        }

        try
        {
            if (_tunnelForward)
            {
                await Adb.RemoveForwardAsync(Serial, _port, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await Adb.RemoveReverseAsync(Serial, Options.SocketName, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch
        {
            // Best effort.
        }

        try
        {
            var tasks = new[] { _videoPumpTask ?? Task.CompletedTask, _audioPumpTask ?? Task.CompletedTask };
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
            // Best effort.
        }

        _pumpCts?.Dispose();
        _lifetime.Dispose();
    }
}
