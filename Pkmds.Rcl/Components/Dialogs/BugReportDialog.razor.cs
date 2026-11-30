namespace Pkmds.Rcl.Components.Dialogs;

public partial class BugReportDialog
{
    private const int MinPrimaryLength = 20;
    private const int MaxCrashMessageLength = 4_000;
    private const int MaxCrashStackLength = 16_000;
    private const string SaveSourceEmulator = "Emulator export";
    private const string SaveSourceCartridge = "Physical cartridge dump";
    private const string SaveSourceDownload = "Downloaded file";
    private const string SaveSourceOther = "Other or not sure";

    // Match the Azure Function's MaxSaveFileSizeBytes so we reject oversized attachments up front
    // instead of silently filing an issue whose save never uploads.
    private const int MaxAttachmentBytes = 8 * 1024 * 1024;

    private static readonly EmailAddressAttribute EmailValidator = new();

    private BugReportCategory category = BugReportCategory.Bug;
    private bool attachSaveFile;

    // Bug-category fields.
    private string actual = string.Empty;
    private string steps = string.Empty;
    private string expected = string.Empty;
    private string reportedSaveSource = string.Empty;
    private string reportedModifiedRom = string.Empty;

    // Feature / Feedback field.
    private string details = string.Empty;

    private bool contactOptIn;
    private string contactEmail = string.Empty;
    private bool isReadingAttachment;
    private bool isSubmitting;
    private string? submitError;

    // Manually-attached file (for the load-failure case where no save is loaded).
    private IBrowserFile? uploadedFile;
    private byte[]? uploadedBytes;
    private string? uploadedFileName;

    private bool IsContactEmailValid => !contactOptIn ||
                                        !string.IsNullOrWhiteSpace(contactEmail) && EmailValidator.IsValid(contactEmail);

    // Save attachment only makes sense for bug reports; feature/feedback don't need a save.
    private bool ShowSaveAttach => CapturedException is not null || category == BugReportCategory.Bug;
    private bool CanAttachOriginal => AppState.OriginalSaveFileBytes is { Length: > 0 };

    private string PrimaryText => (category == BugReportCategory.Bug ? actual : details) ?? string.Empty;

    // No crash short-circuit: the crash path pre-fills `actual` with a template well over the
    // minimum, so crash reports start valid — but if the user clears it, Submit must disable
    // rather than POST whitespace that the function would reject as missing primary text.
    private bool IsPrimaryValid => PrimaryText.Trim().Length >= MinPrimaryLength;

    private bool IsFormValid => IsPrimaryValid && IsContactEmailValid;

    private static Func<string, string?> PrimaryValidation => v =>
        (v?.Trim().Length ?? 0) >= MinPrimaryLength
            ? null
            : $"Please provide at least {MinPrimaryLength} characters of detail.";

    private string? ContactEmailValidation(string value) =>
        !contactOptIn || EmailValidator.IsValid(value)
            ? null
            : "Please enter a valid email address or turn off contact permission.";

    [CascadingParameter]
    private IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter]
    public bool HasSaveFile { get; set; }

    [Parameter]
    public string AppVersion { get; set; } = string.Empty;

    [Parameter]
    public Exception? CapturedException { get; set; }

    [Parameter]
    public string? ErrorContext { get; set; }

    [Inject]
    private IBugReportService BugReportService { get; set; } = null!;

    protected override void OnInitialized()
    {
        if (CapturedException is not { } exception)
        {
            return;
        }

        // Crashes are always bugs, and the structured split doesn't fit a stack dump — route
        // the pre-filled details through the single "actual" field.
        category = BugReportCategory.Bug;
        var message = LimitCrashDetail(ReadOptionalText(() => exception.Message, "exception message"), MaxCrashMessageLength);
        var stack = LimitCrashDetail(ReadOptionalText(() => exception.StackTrace, "stack trace"), MaxCrashStackLength);
        actual =
            (string.IsNullOrWhiteSpace(ErrorContext) ? string.Empty : $"Area: {ErrorContext}\n\n") +
            $"[Crash] {exception.GetType().Name}: {message}" +
            $"\n\nStack trace:\n{stack}" +
            "\n\n--- Additional details ---\nPlease describe what you were doing when this crash occurred:\n\n";
    }

    private async Task OnUploadFileChangedAsync()
    {
        if (uploadedFile is not { } file)
        {
            return;
        }

        submitError = null;
        // Choosing a manual file replaces the original attachment choice, even if reading fails.
        attachSaveFile = false;
        isReadingAttachment = true;

        try
        {
            if (file.Size > MaxAttachmentBytes)
            {
                submitError = "That file is larger than 8 MB. You can still submit without an attachment.";
                ClearUploadedFile();
                return;
            }

            // Read the bytes immediately — IBrowserFile is only valid while the picker is mounted,
            // and any later re-render can invalidate the handle.
            await using var stream = file.OpenReadStream(MaxAttachmentBytes);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            uploadedBytes = ms.ToArray();
            uploadedFileName = file.Name;
        }
        catch (Exception ex)
        {
            Logger.LogDebug("Could not read the report attachment ({ExceptionType})", ex.GetType().Name);
            submitError = "Couldn't read that file. You can try attaching it again or submit without it.";
            ClearUploadedFile();
        }
        finally
        {
            isReadingAttachment = false;
        }
    }

    private void ClearUploadedFile()
    {
        uploadedFile = null;
        uploadedBytes = null;
        uploadedFileName = null;
    }

    private void OnCategoryChanged()
    {
        // Save attachment only applies to bug reports. When the user switches to a category that
        // hides the attach controls, drop any attached file so it can't be silently uploaded on a
        // non-bug report (and isn't stranded in the UI with no way to remove it).
        if (ShowSaveAttach)
        {
            return;
        }

        ClearUploadedFile();
        attachSaveFile = false;
    }

    private void OnContactOptInChanged()
    {
        if (!contactOptIn)
        {
            contactEmail = string.Empty;
        }
    }

    private void Cancel() => MudDialog.Close(DialogResult.Cancel());

    private async Task Submit()
    {
        if (isSubmitting || isReadingAttachment)
        {
            return;
        }

        if (!IsPrimaryValid)
        {
            submitError = $"Please provide at least {MinPrimaryLength} characters of detail.";
            return;
        }

        if (!IsContactEmailValid)
        {
            submitError = "Please provide a valid contact email or turn off contact permission.";
            return;
        }

        isSubmitting = true;
        submitError = null;
        StateHasChanged();

        try
        {
            byte[]? saveBytes = null;
            string? saveFileName = null;
            string? saveGameName = null;
            string? saveRevision = null;
            string? saveFileSource = null;
            string? saveFileType = null;
            string? attachmentWarning = null;
            SaveReportDiagnostics? saveDiagnostics = null;

            // Save diagnostics + attachment only apply to bug reports (and crashes).
            if (ShowSaveAttach && AppState.SaveFile is { } sf)
            {
                saveGameName = ReadOptionalText(() => SaveFileNameDisplay.FriendlyGameName(sf.Version), "game name");
                saveRevision = ReadOptionalText(() => (sf as ISaveFileRevision)?.SaveRevisionString, "save revision");
                // Always populate source/type diagnostics — triagers need to know whether a Gen
                // 1 save came from a VC dump or a physical cartridge even when the user opts
                // out of attaching the save bytes, since legality rules diverge between them.
                saveFileSource = ReadOptionalText(() => SaveSourceDetector.Detect(
                    sf,
                    AppState.SaveFileName,
                    AppState.SaveArchiveContext?.IsManicEmu == true), "save source");
                saveFileType = sf.GetType().Name;
                saveDiagnostics = CollectSaveDiagnostics(sf);
            }

            // A manually-attached file takes precedence; it covers the load-failure case where no
            // save is loaded at all (the whole reason the user is reporting). Gated on
            // ShowSaveAttach so a file attached as a Bug can't ride along after switching to a
            // Feature/Feedback report (where the attach controls are hidden).
            if (ShowSaveAttach && uploadedBytes is { Length: > 0 })
            {
                saveBytes = uploadedBytes;
                saveFileName = uploadedFileName ?? "save.bin";
            }
            else if (ShowSaveAttach && attachSaveFile)
            {
                // Never re-export a potentially broken save from the reporting path. Keep the
                // original evidence (including wrappers) intact, or send the report without a file.
                if (AppState.OriginalSaveFileBytes is { Length: > 0 and <= MaxAttachmentBytes } originalBytes)
                {
                    saveBytes = originalBytes;
                    saveFileName = AppState.SaveFileName ?? "save.bin";
                }
                else
                {
                    attachmentWarning = "Your original save was not attached. It was unavailable or larger than 8 MB.";
                }
            }

            var isBug = category == BugReportCategory.Bug;
            // The endpoint can use the HTTP User-Agent header without depending on browser JS.
            var request = new BugReportRequest(category, AppVersion, string.Empty,
                ContactOptIn: contactOptIn,
                ContactEmail: contactOptIn ? contactEmail.Trim() : null,
                Actual: isBug ? actual : null,
                Steps: isBug && !string.IsNullOrWhiteSpace(steps) ? steps : null,
                Expected: isBug && !string.IsNullOrWhiteSpace(expected) ? expected : null,
                ReportedSaveSource: isBug && !string.IsNullOrWhiteSpace(reportedSaveSource) ? reportedSaveSource : null,
                Details: isBug ? null : details,
                PkhexVersion: IAppState.PkhexVersion,
                SaveFileBytes: saveBytes, SaveFileName: saveFileName, SaveGameName: saveGameName,
                SaveRevision: saveRevision, SaveFileSource: saveFileSource,
                SaveFileType: saveFileType, CapturedException: CapturedException,
                ReportedModifiedRom: isBug ? reportedModifiedRom : null, SaveDiagnostics: saveDiagnostics);
            var result = await BugReportService.SubmitBugReportAsync(request);

            if (result.Success)
            {
                if (attachmentWarning is not null)
                {
                    result = result with { WarningMessage = $"{result.WarningMessage ?? "The report was created."} {attachmentWarning}" };
                }

                MudDialog.Close(DialogResult.Ok(result));
            }
            else
            {
                submitError = result.ErrorMessage ?? "Submission failed. Please try again.";
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug("Report submission did not complete ({ExceptionType})", ex.GetType().Name);
            submitError = "Couldn't confirm that the report was submitted. Your report is still here. Check GitHub before trying again.";
        }
        finally
        {
            isSubmitting = false;
            StateHasChanged();
        }
    }

    private SaveReportDiagnostics? CollectSaveDiagnostics(SaveFile currentSave)
    {
        var original = AppState.OriginalSaveFileBytes;
        if (original is { Length: > 0 })
        {
            try
            {
                // Parse a copy so diagnostics cannot change either the loaded save or the private attachment.
                if (SaveFileLoader.TryLoad((byte[])original.Clone(), AppState.SaveFileName, out var originalSave, out _))
                {
                    return SaveReportDiagnostics.Capture(originalSave, fromOriginalUpload: true, original.Length);
                }
            }
            catch (Exception ex)
            {
                Logger.LogDebug("Could not inspect the original save for bug report diagnostics ({ExceptionType})",
                    ex.GetType().Name);
            }
        }

        try
        {
            return SaveReportDiagnostics.Capture(currentSave, fromOriginalUpload: false, original?.Length);
        }
        catch (Exception ex)
        {
            // Missing diagnostics must not prevent a broken save from being reported.
            Logger.LogDebug("Could not inspect the loaded save for bug report diagnostics ({ExceptionType})",
                ex.GetType().Name);
            return null;
        }
    }

    private string? ReadOptionalText(Func<string?> read, string field)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            Logger.LogDebug("Could not read {Field} for the report ({ExceptionType})", field, ex.GetType().Name);
            return null;
        }
    }

    private static string LimitCrashDetail(string? text, int limit) => text switch
    {
        null or "" => "(Unavailable)",
        _ when text.Length > limit => $"{text[..limit]}\n[Truncated]",
        _ => text,
    };
}
