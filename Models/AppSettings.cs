using System;
using System.Collections.Generic;

namespace CryoUtils.Models
{
    public class AppSettings
    {
        public const string DefaultAnnotationColor = "#E5534B";

        // General
        public string Language { get; set; } = "English"; // "English" or "العربية"
        public string Theme { get; set; } = "Dark"; // "Dark", "Light" or "System"
        public string AccentPreset { get; set; } = "CryoBlue"; // CryoBlue, Cyan, Emerald, Violet, Amber, Rose
        public bool StartWithWindows { get; set; } = false;
        public bool StartWithWindowsAsAdmin { get; set; } = false;
        public bool LaunchInBackground { get; set; } = true;
        public string TrayLeftClickAction { get; set; } = "Dashboard"; // "Dashboard" or "Capture"
        public bool NotificationsEnabled { get; set; } = true;
        public bool ShowPinnedBorder { get; set; } = true;
        public bool PinnedBorderSound { get; set; } = false;
        public int PinnedOpacity { get; set; } = 100;
        public bool PinnedClickThrough { get; set; } = false;
        public bool ContextMenuEnabled { get; set; } = false;
        public bool ScreenshotOnlyMode { get; set; } = false;

        // Module switches
        public bool CaptureEnabled { get; set; } = true;
        public bool ColorPickerEnabled { get; set; } = true;
        public bool WindowPinnerEnabled { get; set; } = true;
        public bool CompressorEnabled { get; set; } = true;
        public bool ClipboardHistoryEnabled { get; set; } = false;

        // Hotkeys
        public string CaptureHotkeyModifiers { get; set; } = "";
        public string CaptureHotkeyKey { get; set; } = "PrintScreen";
        public string ColorPickerHotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string ColorPickerHotkeyKey { get; set; } = "C";
        public string WindowPinnerHotkeyModifiers { get; set; } = "Ctrl+Win";
        public string WindowPinnerHotkeyKey { get; set; } = "T";
        public string PlainPasteHotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string PlainPasteHotkeyKey { get; set; } = "V";
        public string ClipboardHotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string ClipboardHotkeyKey { get; set; } = "H";
        public string WorkbenchHotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string WorkbenchHotkeyKey { get; set; } = "W";
        public string ReplayHotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string ReplayHotkeyKey { get; set; } = "R";
        public string LiveDrawHotkeyModifiers { get; set; } = "Ctrl+Shift";
        public string LiveDrawHotkeyKey { get; set; } = "D";
        public string ActiveWindowSnapHotkeyModifiers { get; set; } = "Ctrl+Alt";
        public string ActiveWindowSnapHotkeyKey { get; set; } = "S";
        public string RecordHotkeyModifiers { get; set; } = "Ctrl+Alt";
        public string RecordHotkeyKey { get; set; } = "R";
        public bool PrintScreenFallbackSuggested { get; set; } = false;

        // Capture
        public string SaveFolder { get; set; } = "";
        public bool QuickSave { get; set; } = false;
        public int SavedCapturesLimit { get; set; } = 50;
        public string RecentCapturesScope { get; set; } = "Session"; // "Session" or "AllTime"
        public string ImageFormat { get; set; } = "PNG"; // PNG, JPG, WEBP
        public string ActiveCaptureProfile { get; set; } = "Default"; // Default, Discord, BugReport, OcrOnly
        public bool PrettyFrameExport { get; set; } = false;
        public bool AutoCopyCapture { get; set; } = true;
        public bool CaptureSound { get; set; } = false;
        public bool ShowCaptureLoupe { get; set; } = false;
        public bool HoverWindowHighlight { get; set; } = true;
        public bool InstantCaptureCopy { get; set; } = false;
        public bool ShowCursorCoordinates { get; set; } = false;
        public bool CaptureMouseCursor { get; set; } = false;
        public bool UseWgcScreenshotEngine { get; set; } = false;
        public string CaptureRightClickAction { get; set; } = "GoBack"; // GoBack, GoBackThenClose, Close, ContextMenu, Nothing
        public string OcrLanguageTag { get; set; } = "";
        public bool OcrShowColors { get; set; } = true;
        public bool OcrLibraryIndexingEnabled { get; set; } = true;
        public bool ArchiveCopiedCaptures { get; set; } = true;
        public bool CloudUploadEnabled { get; set; } = true;
        public bool CloudUploadConsentAccepted { get; set; } = false;
        public string UploadProvider { get; set; } = "Catbox"; // Catbox or LocalFolder
        public int LocalUploadExpiryHours { get; set; } = 72;
        public int CaptureDelaySeconds { get; set; } = 0;
        public string AnnotationColor { get; set; } = DefaultAnnotationColor;
        public string ColorFormat { get; set; } = "HEX";
        public int AnnotationThickness { get; set; } = 3;
        public int StepStartNumber { get; set; } = 1;
        public double? LastCaptureX { get; set; }
        public double? LastCaptureY { get; set; }
        public double? LastCaptureWidth { get; set; }
        public double? LastCaptureHeight { get; set; }

        // GIF / recorder
        public int GifFps { get; set; } = 15;
        public string RecorderFormat { get; set; } = "GIF"; // GIF or MP4
        public string RecorderCodec { get; set; } = "H264"; // H264 or HEVC
        public string RecorderSourceMode { get; set; } = "Region"; // Region or ActiveWindow
        public int MaxRecordingSeconds { get; set; } = 300;
        public bool RecorderCopyOnStop { get; set; } = true;
        public int RecorderFps { get; set; } = 30;
        public string RecorderResolution { get; set; } = "Source"; // Source, 720p, 1080p, 1440p, 2160p
        public string RecorderQuality { get; set; } = "Medium"; // Low, Medium, High, Custom
        public int RecorderBitrateMbps { get; set; } = 0; // 0 = auto
        public bool RecorderSystemAudio { get; set; } = false;
        public bool RecorderMicrophone { get; set; } = false;
        public string RecorderSystemAudioDeviceId { get; set; } = "";
        public string RecorderMicrophoneDeviceId { get; set; } = "";
        public bool RecorderCursorHighlight { get; set; } = true;
        public bool RecorderClickEffects { get; set; } = true;
        public bool RecorderKeystrokeHud { get; set; } = false;
        public bool RecorderWebcam { get; set; } = false;
        public bool RecorderTrimBeforeSave { get; set; } = true;
        public bool RecorderHideBorder { get; set; } = true;
        public bool RecorderAudioAppOnly { get; set; } = false;
        public int RecorderTargetSizeMb { get; set; } = 0; // 0 = Off, 10, 25, 50
        public bool RecorderShowHud { get; set; } = false;
        public bool ReplayEnabled { get; set; } = false;
        public int ReplaySeconds { get; set; } = 30;
        public string ReplayMonitor { get; set; } = "Primary"; // Primary or Cursor
        public int ReplayDiskBudgetGb { get; set; } = 4;

        // Tools
        public string CompressorPreset { get; set; } = "Discord";
        public int CompressorQuality { get; set; } = 82;
        public int CompressorScale { get; set; } = 100;
        public List<string> RecentColors { get; set; } = new();

        // Clipboard
        public bool ClipboardAutoClearSensitive { get; set; } = true;
        public int ClipboardAutoClearSeconds { get; set; } = 60;
        public int ClipboardHistoryLimit { get; set; } = 40;
        public bool ClipboardPersistenceEnabled { get; set; } = false;
        public int ClipboardExpirationMinutes { get; set; } = 0;

        // Window pinner
        public bool PinnerRestoreEnabled { get; set; } = true;
        public List<string> PinnerExclusions { get; set; } = new();

        // Post-capture workflows
        public bool WorkflowsEnabled { get; set; } = true;

        // Updates
        public bool AutomaticUpdateChecks { get; set; } = true;
        public bool AutoInstallUpdates { get; set; } = false;
        public string UpdateChannel { get; set; } = "Stable";
        public bool SaveRollbackOnUpdate { get; set; } = true;
        public string SkippedUpdateVersion { get; set; } = "";
        public DateTime? UpdateSnoozedUntilUtc { get; set; }
        public DateTime? LastUpdateCheckUtc { get; set; }
        public string LastUpdateOutcome { get; set; } = "";
        public string LastUpdateVersion { get; set; } = "";
        public string LastUpdateDetail { get; set; } = "";
        public string LastNotifiedUpdateVersion { get; set; } = "";

        // Window
        public bool AnchorToTray { get; set; } = true;
        public double? WindowLeft { get; set; }
        public double? WindowTop { get; set; }
        public double? WindowWidth { get; set; }
        public double? WindowHeight { get; set; }
        public bool WindowSizeCustomized { get; set; } = false;
        public bool ActivityCenterExpanded { get; set; } = false;
        public bool RecentCapturesExpanded { get; set; } = true;
        public bool RecentCompactRows { get; set; } = false;
    }
}
