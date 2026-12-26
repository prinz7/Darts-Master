using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.OS;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using DartsMaster.Application;
using DartsMaster.UI.Resources;
using Java.Util.Concurrent;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace DartsMaster.Android;

/// <summary>Shows the camera image until a QR code is found. The images never leave this class.</summary>
[Activity(Theme = "@style/AppTheme", ScreenOrientation = ScreenOrientation.Portrait, Exported = false)]
public sealed class ScannerActivity : Activity, ISurfaceHolderCallback, ImageReader.IOnImageAvailableListener
{
    private const int Width = 1280;
    private const int Height = 720;

    private static TaskCompletionSource<string?>? _result;

    private readonly QRCodeReader _decoder = new();
    private HandlerThread? _thread;
    private Handler? _handler;
    private ImageReader? _reader;
    private CameraDevice? _camera;
    private CameraCaptureSession? _session;
    private SurfaceView? _preview;
    private bool _hasSurface;
    private bool _isResumed;

    /// <summary>Text of the first code found, null if cancelled.</summary>
    public static Task<string?> ScanAsync(Activity owner)
    {
        _result?.TrySetResult(null);
        _result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.StartActivity(new Intent(owner, typeof(ScannerActivity)));
        return _result.Task;
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _preview = new SurfaceView(this);
        _preview.Holder!.SetFixedSize(Width, Height);
        _preview.Holder.AddCallback(this);
        var hint = new TextView(this) { Text = Strings.Sync_ScanHint, TextSize = 18, Gravity = GravityFlags.Center };
        hint.SetTextColor(Color.White);
        hint.SetBackgroundColor(Color.Argb(160, 0, 0, 0));
        var padding = (int)(20 * Resources!.DisplayMetrics!.Density);
        hint.SetPadding(padding, padding, padding, padding * 3);
        var layout = new FrameLayout(this);
        layout.SetBackgroundColor(Color.Black);

        // The sensor is mounted sideways, so in portrait the image is higher than wide.
        var width = Resources.DisplayMetrics.WidthPixels;
        layout.AddView(_preview, new FrameLayout.LayoutParams(width, width * Width / Height, GravityFlags.Center));
        layout.AddView(hint, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom));
        SetContentView(layout);
        if (CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
        {
            RequestPermissions([Manifest.Permission.Camera], 1);
        }
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (grantResults.Contains(Permission.Granted))
        {
            Start();
        }
        else if (grantResults.Length > 0)
        {
            Fail();
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        _isResumed = true;
        Start();
    }

    protected override void OnPause()
    {
        _isResumed = false;
        Stop();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        if (IsFinishing)
        {
            _result?.TrySetResult(null);
        }

        base.OnDestroy();
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height)
    {
        _hasSurface = width == Width && height == Height;
        Start();
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        _hasSurface = false;
        Stop();
    }

    public void OnImageAvailable(ImageReader? reader)
    {
        using var image = reader?.AcquireLatestImage();
        if (image?.GetPlanes() is not [var plane, ..] || plane.Buffer is not { } buffer)
        {
            return;
        }

        // The first plane is the brightness, which is all a QR code needs.
        var pixels = new byte[buffer.Remaining()];
        buffer.Get(pixels);
        var stride = plane.RowStride;
        image.Close();
        var source = new PlanarYUVLuminanceSource(pixels, stride, pixels.Length / stride, 0, 0, Math.Min(Width, stride), pixels.Length / stride, false);
        if (_decoder.decode(new BinaryBitmap(new HybridBinarizer(source))) is { Text: { } text })
        {
            _result?.TrySetResult(text);
            Finish();
        }
    }

    private void Start()
    {
        if (!_isResumed || !_hasSurface || _thread is not null || CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
        {
            return;
        }

        _thread = new HandlerThread("scanner");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
        _reader = ImageReader.NewInstance(Width, Height, ImageFormatType.Yuv420888, 2);
        _reader.SetOnImageAvailableListener(this, _handler);
        try
        {
            var cameras = (CameraManager)GetSystemService(CameraService)!;
            var ids = cameras.GetCameraIdList();
            var back = ids.FirstOrDefault(id =>
                cameras.GetCameraCharacteristics(id).Get(CameraCharacteristics.LensFacing!) is Java.Lang.Integer facing
                && facing.IntValue() == (int)LensFacing.Back) ?? ids.FirstOrDefault();
            if (back is null)
            {
                Fail();
                return;
            }

            cameras.OpenCamera(back, new CameraCallback(this), _handler);
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            Fail();
        }
    }

    private void Stop()
    {
        _session?.Close();
        _camera?.Close();
        _reader?.Close();
        _thread?.QuitSafely();
        (_session, _camera, _reader, _thread, _handler) = (null, null, null, null, null);
    }

    private void Fail()
    {
        _result?.TrySetException(new AppException(AppError.CameraUnavailable));
        RunOnUiThread(Finish);
    }

    private void OnOpened(CameraDevice camera) => RunOnUiThread(() =>
    {
        // Meanwhile the user may have left.
        if (_reader?.Surface is not { } frames || _preview?.Holder?.Surface is not { } preview)
        {
            camera.Close();
            return;
        }

        _camera = camera;
        try
        {
            camera.CreateCaptureSession(new SessionConfiguration(
                (int)SessionType.Regular,
                [new OutputConfiguration(preview), new OutputConfiguration(frames)],
                Executors.NewSingleThreadExecutor()!,
                new SessionCallback(this, preview, frames)));
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException or Java.Lang.IllegalArgumentException)
        {
            Fail();
        }
    });

    private void OnConfigured(CameraCaptureSession session, Surface preview, Surface frames) => RunOnUiThread(() =>
    {
        if (_camera is not { } camera)
        {
            return;
        }

        _session = session;
        try
        {
            var request = camera.CreateCaptureRequest(CameraTemplate.Preview);
            request.AddTarget(preview);
            request.AddTarget(frames);
            request.Set(CaptureRequest.ControlAfMode!, (int)ControlAFMode.ContinuousPicture);
            session.SetRepeatingRequest(request.Build(), null, _handler);
        }
        catch (Exception e) when (e is CameraAccessException or Java.Lang.IllegalStateException)
        {
            Fail();
        }
    });

    private sealed class CameraCallback(ScannerActivity owner) : CameraDevice.StateCallback
    {
        public override void OnOpened(CameraDevice camera) => owner.OnOpened(camera);

        public override void OnDisconnected(CameraDevice camera) => camera.Close();

        public override void OnError(CameraDevice camera, [GeneratedEnum] CameraError error)
        {
            camera.Close();
            owner.Fail();
        }
    }

    private sealed class SessionCallback(ScannerActivity owner, Surface preview, Surface frames) : CameraCaptureSession.StateCallback
    {
        public override void OnConfigured(CameraCaptureSession session) => owner.OnConfigured(session, preview, frames);

        public override void OnConfigureFailed(CameraCaptureSession session) => owner.Fail();
    }
}
