using System.Text.Json;
using System.Xml;
using Vectorer.Abstractions.Documents;
using Vectorer.App.Localization;
using Vectorer.App.Services;
using Vectorer.Core;

namespace Vectorer.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private DocumentRecoveryStore? _recoveryStore;
    private RecoveryLease? _recoveryLease;
    private Task _recoveryWrite = Task.CompletedTask;
    private long _documentRevision;
    private long _recoveredRevision = -1;

    public async Task InitializeDocumentRecoveryAsync(string? directory = null)
    {
        if (_recoveryStore is not null || FileDialogs is not { } dialogs) return;
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vectorer", "Recovery");
        var store = new DocumentRecoveryStore(directory);
        _recoveryStore = store;
        RecoveryLease? candidate = null;
        try
        {
            candidate = await Task.Run(store.FindLatest);
            if (candidate is null) return;
            var decision = await dialogs.ConfirmRecoveryAsync(candidate.SavedAt.ToLocalTime());
            if (decision == RecoveryDecision.Discard)
            {
                await Task.Run(candidate.Delete);
                return;
            }
            if (decision != RecoveryDecision.Recover) return;
            var contents = await candidate.ReadAsync() ?? throw new JsonException("The recovery copy is empty.");
            var document = await Task.Run(() => _svgSerializer.DeserializeFromString(contents.Svg));
            ReplaceDocument(document, null);
            if (Uri.TryCreate(contents.ProtectedSource, UriKind.Absolute, out var original))
                _protectedSvgSource = new EditorFile(Path.GetFileName(original.LocalPath),
                    () => throw new InvalidOperationException(), () => throw new InvalidOperationException(), original);
            _untrackedChanges = true;
            NotifyDocumentState();
            _recoveryLease = candidate;
            candidate = null;
            _recoveredRevision = _documentRevision;
            SetStatus(nameof(Strings.Status_DrawingRecovered));
        }
        catch (Exception ex) when (IsRecoveryError(ex))
        {
            SetStatus(nameof(Strings.Status_RecoveryFailed), ex.Message);
        }
        finally { candidate?.Dispose(); }
    }

    public async Task CaptureDocumentRecoveryAsync()
    {
        if (_recoveryStore is not { } store || !_recoveryWrite.IsCompleted || IsBusy || IsInteracting
            || IsTextEditing || _paintGesture is not null)
            return;
        if (!HasUnsavedChanges)
        {
            await ClearDocumentRecoveryAsync();
            return;
        }
        if (_documentRevision == _recoveredRevision) return;

        var revision = _documentRevision;
        try
        {
            var snapshot = SceneNodeCloner.CloneDocument(CurrentDocument);
            var original = _protectedSvgSource?.Location?.AbsoluteUri;
            _recoveryWrite = StoreSnapshotAsync(store, snapshot, original, revision);
            await _recoveryWrite;
        }
        catch (Exception ex) when (IsRecoveryError(ex))
        {
            SetStatus(nameof(Strings.Status_RecoveryFailed), ex.Message);
        }
    }

    private async Task StoreSnapshotAsync(DocumentRecoveryStore store, SvgDocument snapshot, string? original, long revision)
    {
        _recoveryLease ??= await Task.Run(store.Create);
        var lease = _recoveryLease;
        await Task.Run(() => lease.WriteAsync(new RecoveryContents(_svgSerializer.SerializeToString(snapshot), original)));
        _recoveredRevision = revision;
    }

    public async Task ClearDocumentRecoveryAsync()
    {
        try { await _recoveryWrite; }
        catch (Exception ex) when (IsRecoveryError(ex)) { /* The previous snapshot can still be cleared. */ }
        if (_recoveryLease is not { } lease) return;
        _recoveryLease = null;
        _recoveredRevision = -1;
        try
        {
            await Task.Run(lease.Delete);
        }
        catch (Exception ex) when (IsRecoveryError(ex))
        {
            lease.Dispose();
            SetStatus(nameof(Strings.Status_RecoveryFailed), ex.Message);
        }
    }

    private static bool IsRecoveryError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or XmlException or JsonException or ArgumentException or NotSupportedException;
}
