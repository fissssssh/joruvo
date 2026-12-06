using System.ComponentModel;
using System.Runtime.CompilerServices;
using Joruvo.Core.Dependencies;

namespace Joruvo.App;

public enum DependencyRowState
{
    Waiting,
    Working,
    Done,
    Failed,
}

/// <summary>One row in the dependency setup dialog (bindable, UI-thread only).</summary>
public sealed class DependencyRow : INotifyPropertyChanged
{
    private string _status = "待下载";
    private string _detail = string.Empty;
    private double _progress;
    private bool _isIndeterminate;
    private DependencyRowState _state = DependencyRowState.Waiting;

    public DependencyRow(DependencyStatus status)
    {
        Kind = status.Kind;
        Title = status.Kind switch
        {
            DependencyKind.Adb => "adb（Android 调试桥）",
            DependencyKind.Ffmpeg => "FFmpeg 运行库",
            DependencyKind.ScrcpyServer => "scrcpy-server 5.0.1",
            _ => status.Id,
        };

        Description = status.Kind switch
        {
            DependencyKind.Adb => "Android SDK Platform-Tools，用于发现设备、建立 USB / 无线投屏通道。",
            DependencyKind.Ffmpeg => "FFmpeg 9.x 共享 LGPL DLL，用于视频/音频解码（约 83 MB）。",
            DependencyKind.ScrcpyServer => "推送到手机的投屏服务端 jar（约 0.7 MB，Apache-2.0）。",
            _ => string.Empty,
        };

        if (status.Present)
        {
            MarkPresent(status.Path);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DependencyKind Kind { get; }

    public string Title { get; }

    public string Description { get; }

    public bool Present => _state == DependencyRowState.Done;

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string Detail
    {
        get => _detail;
        private set => Set(ref _detail, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        private set => Set(ref _isIndeterminate, value);
    }

    public DependencyRowState State
    {
        get => _state;
        private set => Set(ref _state, value);
    }

    public void MarkPresent(string? path)
    {
        State = DependencyRowState.Done;
        Status = "已就绪";
        Detail = path ?? string.Empty;
        Progress = 1;
        IsIndeterminate = false;
    }

    public void MarkQueued()
    {
        State = DependencyRowState.Waiting;
        Status = "待下载";
        Detail = string.Empty;
        Progress = 0;
        IsIndeterminate = false;
    }

    public void MarkWorking(
        string status,
        string? detail = null,
        double? fraction = null,
        bool indeterminate = false)
    {
        State = DependencyRowState.Working;
        Status = status;
        if (detail is not null)
        {
            Detail = detail;
        }

        if (fraction is { } value)
        {
            Progress = Math.Clamp(value, 0d, 1d);
            IsIndeterminate = false;
        }
        else
        {
            IsIndeterminate = indeterminate;
        }
    }

    public void MarkFailed(string error)
    {
        State = DependencyRowState.Failed;
        Status = "失败";
        Detail = error;
        IsIndeterminate = false;
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
