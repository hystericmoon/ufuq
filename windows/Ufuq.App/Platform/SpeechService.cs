using Windows.Media.SpeechRecognition;

namespace Ufuq.App.Platform;

internal sealed class SpeechService : IDisposable
{
    private SpeechRecognizer? _recognizer;
    private string _committed = string.Empty;
    private string _hypothesis = string.Empty;

    public bool IsRecording { get; private set; }
    public string Transcript => string.IsNullOrWhiteSpace(_hypothesis)
        ? _committed
        : string.IsNullOrWhiteSpace(_committed) ? _hypothesis : $"{_committed} {_hypothesis}";
    public string? StatusMessage { get; private set; }
    public event Action? Changed;

    public async Task ToggleRecordingAsync()
    {
        if (IsRecording) await StopAsync(copyToClipboard: true);
        else await StartAsync();
    }

    public async Task StartAsync()
    {
        if (IsRecording) return;
        try
        {
            StatusMessage = "Starting...";
            Changed?.Invoke();

            _recognizer?.Dispose();
            _recognizer = new SpeechRecognizer();
            await _recognizer.CompileConstraintsAsync();

            _recognizer.ContinuousRecognitionSession.ResultGenerated += (_, args) =>
            {
                var txt = args.Result.Text?.Trim();
                if (!string.IsNullOrEmpty(txt))
                {
                    _committed = string.IsNullOrEmpty(_committed) ? txt : $"{_committed} {txt}";
                    _hypothesis = string.Empty;
                    Changed?.Invoke();
                }
            };
            _recognizer.HypothesisGenerated += (_, args) =>
            {
                _hypothesis = args.Hypothesis.Text?.Trim() ?? string.Empty;
                Changed?.Invoke();
            };
            _recognizer.ContinuousRecognitionSession.Completed += (_, _) =>
            {
                IsRecording = false;
                Changed?.Invoke();
            };

            await _recognizer.ContinuousRecognitionSession.StartAsync();
            IsRecording = true;
            StatusMessage = "Listening...";
            Changed?.Invoke();
        }
        catch
        {
            IsRecording = false;
            StatusMessage = "Enable Speech Recognition in Windows Settings";
            Changed?.Invoke();
        }
    }

    public async Task StopAsync(bool copyToClipboard = true)
    {
        if (!IsRecording || _recognizer is null) return;
        try
        {
            await _recognizer.ContinuousRecognitionSession.StopAsync();
        }
        catch { }
        IsRecording = false;
        var text = Transcript.Trim();
        if (copyToClipboard && !string.IsNullOrEmpty(text))
        {
            NativeWin32.TryWriteClipboardText(text);
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            StatusMessage = $"Copied {words} word{(words == 1 ? "" : "s")}";
        }
        else
        {
            StatusMessage = null;
        }
        Changed?.Invoke();
    }

    public void CopyTranscript()
    {
        var text = Transcript.Trim();
        if (string.IsNullOrEmpty(text)) return;
        NativeWin32.TryWriteClipboardText(text);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        StatusMessage = $"Copied {words} word{(words == 1 ? "" : "s")}";
        Changed?.Invoke();
    }

    public void Clear()
    {
        if (IsRecording) _ = StopAsync(copyToClipboard: false);
        _committed = string.Empty;
        _hypothesis = string.Empty;
        StatusMessage = null;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        try { _recognizer?.Dispose(); } catch { }
        _recognizer = null;
    }
}
