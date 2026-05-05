using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using SapiSynth = System.Speech.Synthesis.SpeechSynthesizer;
using SapiState = System.Speech.Synthesis.SynthesizerState;
using WinRtSynth = Windows.Media.SpeechSynthesis.SpeechSynthesizer;
using WpfMediaPlayer = System.Windows.Media.MediaPlayer;

namespace TextToSpeech;

public partial class MainWindow : Window
{
    private enum TtsEngine { Sapi, WinRt }

    private sealed record VoiceEntry(TtsEngine Engine, string Id, string DisplayName);

    private readonly SapiSynth _sapi = new();
    private readonly WpfMediaPlayer _player = new();
    private readonly List<VoiceEntry> _voices = new();

    private string? _tempWav;
    private bool _isPaused;
    private TtsEngine _active = TtsEngine.Sapi;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closed += OnClosed;

        _sapi.SpeakStarted += (_, __) => Dispatcher.Invoke(() => SetStatus("Speaking...", true));
        _sapi.SpeakCompleted += Sapi_SpeakCompleted;

        _player.MediaEnded += (_, __) => Dispatcher.Invoke(() => OnPlaybackFinished(cancelled: false));
        _player.MediaFailed += (_, e) => Dispatcher.Invoke(() =>
            OnPlaybackFinished(cancelled: false, error: e.ErrorException?.Message));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadVoices();
        _sapi.SetOutputToDefaultAudioDevice();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        try { _sapi.SpeakAsyncCancelAll(); _sapi.Dispose(); } catch { }
        try { _player.Stop(); _player.Close(); } catch { }
        CleanupTempWav();
    }

    private void LoadVoices()
    {
        // Classic SAPI5 voices (Desktop)
        foreach (var v in _sapi.GetInstalledVoices()
                                .Where(v => v.Enabled)
                                .Select(v => v.VoiceInfo))
        {
            _voices.Add(new VoiceEntry(
                TtsEngine.Sapi, v.Name,
                $"{v.Name}  —  {v.Culture.Name}, {v.Gender}  (Desktop)"));
        }

        // Modern OneCore voices — Windows ships many of these for free
        try
        {
            foreach (var v in WinRtSynth.AllVoices)
            {
                _voices.Add(new VoiceEntry(
                    TtsEngine.WinRt, v.Id,
                    $"{v.DisplayName}  —  {v.Language}, {v.Gender}  (Modern)"));
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Modern voices unavailable: {ex.Message}", false);
        }

        if (_voices.Count == 0)
        {
            VoiceComboBox.IsEnabled = false;
            SpeakButton.IsEnabled = false;
            SaveWavButton.IsEnabled = false;
            SetStatus("No TTS voices found on this system.", false, error: true);
            return;
        }

        foreach (var v in _voices) VoiceComboBox.Items.Add(v.DisplayName);
        VoiceComboBox.SelectedIndex = 0;
        SetStatus($"Ready  ·  {_voices.Count} voices available", false);
    }

    private VoiceEntry? CurrentVoice()
    {
        var i = VoiceComboBox.SelectedIndex;
        return i >= 0 && i < _voices.Count ? _voices[i] : null;
    }

    // -10..+10 slider → 0.5..2.0x speaking rate (exponential so 0 maps to 1.0x)
    private static double RateSliderToWinRt(double slider) =>
        Math.Clamp(Math.Pow(2.0, slider / 10.0), 0.5, 2.0);

    private async void SpeakButton_Click(object sender, RoutedEventArgs e)
    {
        var text = InputTextBox.Text?.Trim();
        if (string.IsNullOrEmpty(text)) { SetStatus("Please enter some text first.", false); return; }
        var voice = CurrentVoice();
        if (voice == null) { SetStatus("No voice selected.", false); return; }

        StopAll();
        _isPaused = false;
        PauseButton.Content = "❚❚  Pause";
        SpeakButton.IsEnabled = false;
        PauseButton.IsEnabled = true;
        StopButton.IsEnabled = true;
        _active = voice.Engine;

        if (voice.Engine == TtsEngine.Sapi)
        {
            try
            {
                _sapi.SetOutputToDefaultAudioDevice();
                _sapi.SelectVoice(voice.Id);
                _sapi.Rate = (int)RateSlider.Value;
                _sapi.Volume = (int)VolumeSlider.Value;
                _sapi.SpeakAsync(text);
            }
            catch (Exception ex)
            {
                SetStatus($"Error: {ex.Message}", false, error: true);
                ResetButtons();
            }
        }
        else
        {
            try
            {
                SetStatus("Synthesizing...", true);
                var path = await SynthesizeWinRtAsync(text, voice.Id);
                _tempWav = path;
                _player.Volume = VolumeSlider.Value / 100.0;
                _player.Open(new Uri(path));
                _player.Play();
                SetStatus("Speaking...", true);
            }
            catch (Exception ex)
            {
                SetStatus($"Error: {ex.Message}", false, error: true);
                ResetButtons();
                CleanupTempWav();
            }
        }
    }

    private async Task<string> SynthesizeWinRtAsync(string text, string voiceId)
    {
        using var synth = new WinRtSynth();
        var voice = WinRtSynth.AllVoices.FirstOrDefault(v => v.Id == voiceId)
                    ?? throw new InvalidOperationException("Voice not found.");
        synth.Voice = voice;
        synth.Options.SpeakingRate = RateSliderToWinRt(RateSlider.Value);
        synth.Options.AudioVolume  = VolumeSlider.Value / 100.0;

        using var stream = await synth.SynthesizeTextToStreamAsync(text);
        var path = Path.Combine(Path.GetTempPath(), $"tts_{Guid.NewGuid():N}.wav");
        using (var fs = File.Create(path))
        using (var input = stream.AsStreamForRead())
        {
            await input.CopyToAsync(fs);
        }
        return path;
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_active == TtsEngine.Sapi)
        {
            if (_sapi.State == SapiState.Speaking)
            {
                _sapi.Pause();
                _isPaused = true;
                PauseButton.Content = "▶  Resume";
                SetStatus("Paused", false);
            }
            else if (_sapi.State == SapiState.Paused)
            {
                _sapi.Resume();
                _isPaused = false;
                PauseButton.Content = "❚❚  Pause";
                SetStatus("Speaking...", true);
            }
        }
        else
        {
            if (!_isPaused)
            {
                _player.Pause();
                _isPaused = true;
                PauseButton.Content = "▶  Resume";
                SetStatus("Paused", false);
            }
            else
            {
                _player.Play();
                _isPaused = false;
                PauseButton.Content = "❚❚  Pause";
                SetStatus("Speaking...", true);
            }
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        StopAll();
        OnPlaybackFinished(cancelled: true);
    }

    private void StopAll()
    {
        try
        {
            _sapi.SpeakAsyncCancelAll();
            if (_sapi.State == SapiState.Paused) _sapi.Resume();
        }
        catch { }
        try { _player.Stop(); _player.Close(); } catch { }
        CleanupTempWav();
    }

    private void OnPlaybackFinished(bool cancelled, string? error = null)
    {
        _isPaused = false;
        PauseButton.Content = "❚❚  Pause";
        ResetButtons();
        if (error != null)      SetStatus($"Error: {error}", false, error: true);
        else if (cancelled)     SetStatus("Stopped", false);
        else                    SetStatus("Ready", false);
        CleanupTempWav();
    }

    private void ResetButtons()
    {
        SpeakButton.IsEnabled = true;
        PauseButton.IsEnabled = false;
        StopButton.IsEnabled = false;
    }

    private void CleanupTempWav()
    {
        if (_tempWav == null) return;
        try { _player.Close(); } catch { }
        try { File.Delete(_tempWav); } catch { /* will get cleaned by Windows temp */ }
        _tempWav = null;
    }

    private async void SaveWavButton_Click(object sender, RoutedEventArgs e)
    {
        var text = InputTextBox.Text?.Trim();
        if (string.IsNullOrEmpty(text)) { SetStatus("Please enter some text first.", false); return; }
        var voice = CurrentVoice();
        if (voice == null) { SetStatus("No voice selected.", false); return; }

        var dialog = new SaveFileDialog
        {
            Filter = "WAV audio (*.wav)|*.wav",
            FileName = "speech.wav",
            DefaultExt = ".wav"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            StopAll();
            if (voice.Engine == TtsEngine.Sapi)
            {
                _sapi.SelectVoice(voice.Id);
                _sapi.Rate = (int)RateSlider.Value;
                _sapi.Volume = (int)VolumeSlider.Value;
                _sapi.SetOutputToWaveFile(dialog.FileName);
                _sapi.Speak(text);
                _sapi.SetOutputToDefaultAudioDevice();
            }
            else
            {
                var temp = await SynthesizeWinRtAsync(text, voice.Id);
                File.Copy(temp, dialog.FileName, overwrite: true);
                try { File.Delete(temp); } catch { }
            }
            SetStatus($"Saved: {dialog.FileName}", false);
        }
        catch (Exception ex)
        {
            try { _sapi.SetOutputToDefaultAudioDevice(); } catch { }
            SetStatus($"Save failed: {ex.Message}", false, error: true);
        }
    }

    private void RateSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RateValueText != null) RateValueText.Text = ((int)e.NewValue).ToString();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeValueText != null) VolumeValueText.Text = ((int)e.NewValue).ToString();
        // WPF MediaPlayer volume can update live while playing
        if (_active == TtsEngine.WinRt) _player.Volume = e.NewValue / 100.0;
    }

    private void Sapi_SpeakCompleted(object? sender, System.Speech.Synthesis.SpeakCompletedEventArgs e)
    {
        Dispatcher.Invoke(() => OnPlaybackFinished(cancelled: e.Cancelled, error: e.Error?.Message));
    }

    private void AddVoicesLink_Click(object sender, RoutedEventArgs e)
    {
        // Opens Windows Settings → Time & Language → Speech, where users can
        // install additional Modern (OneCore) voices by adding language packs.
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:speech",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open Settings: {ex.Message}", false, error: true);
        }
    }

    private void SetStatus(string message, bool active, bool error = false)
    {
        StatusText.Text = message;
        if (error)
            StatusDot.Fill = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
        else if (active)
            StatusDot.Fill = (Brush)FindResource("AccentBrush");
        else
            StatusDot.Fill = (Brush)FindResource("MutedBrush");
    }
}
