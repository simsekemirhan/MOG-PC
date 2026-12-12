using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MOG.Services;

namespace MOG.ViewModels;

public sealed class ChatMessage
{
    public bool IsUser { get; init; }
    public bool IsTool { get; init; }
    public bool IsAi => !IsUser && !IsTool;
    public string Text { get; init; } = "";
}

public sealed partial class ChatViewModel : ObservableObject
{
    private readonly MogContext _ctx;
    private CancellationTokenSource? _cts;

    public ObservableCollection<ChatMessage> Messages { get; } = new();
    public ObservableCollection<GeminiModel> Models { get; } = new();

    [ObservableProperty] private string _input = "";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _hasKey;
    [ObservableProperty] private string _keyMessage = "";
    [ObservableProperty] private string? _selectedModel;

    public ChatViewModel(MogContext ctx)
    {
        _ctx = ctx;
        HasKey = ctx.Gemini.Key != null;
        if (HasKey)
        {
            SelectedModel = ctx.Settings.Data.GeminiModel is { Length: > 0 } m ? m : GeminiService.PreferredModel;
            Models.Add(new GeminiModel(SelectedModel!, SelectedModel!));
        }
    }

    partial void OnSelectedModelChanged(string? value)
    {
        if (string.IsNullOrEmpty(value) || value == _ctx.Settings.Data.GeminiModel) return;
        _ctx.Settings.Data.GeminiModel = value;
        _ctx.Settings.Data.LastInteractionId = "";   // model değişince yeni konuşma
        _ctx.Settings.Save();
    }

    public async Task InitAsync()
    {
        if (!HasKey) return;
        var (ok, msg) = await _ctx.Gemini.LoadModelsAsync();
        KeyMessage = msg;
        if (ok) FillModels();
    }

    private void FillModels()
    {
        var cur = _ctx.Settings.Data.GeminiModel;
        Models.Clear();
        foreach (var m in _ctx.Gemini.Models) Models.Add(m);
        SelectedModel = cur;
    }

    /// <summary>Anahtarı doğrular (model listesi + test çağrısı); başarılıysa DPAPI ile saklar.</summary>
    public async Task<bool> SaveKeyAsync(string key)
    {
        key = (key ?? "").Trim();
        if (!GeminiService.LooksLikeKey(key)) { KeyMessage = "Anahtar biçimi tanınmadı: AIza… veya AQ.… ile başlamalı, boşluk içermemeli."; return false; }
        KeyMessage = "Doğrulanıyor…";
        var (ok, msg) = await _ctx.Gemini.LoadModelsAsync(key);
        if (!ok) { KeyMessage = "❌ " + msg; return false; }
        _ctx.Settings.SetGeminiKey(key);
        HasKey = true;
        FillModels();
        var (tok, tmsg) = await _ctx.Gemini.TestAsync();
        KeyMessage = tok ? "✅ " + tmsg : "⚠ Anahtar geçerli ama test başarısız: " + tmsg;
        return true;
    }

    public async Task<string> TestConnectionAsync()
    {
        var (ok, msg) = await _ctx.Gemini.TestAsync();
        KeyMessage = (ok ? "✅ " : "❌ ") + msg;
        return KeyMessage;
    }

    public void RemoveKey()
    {
        _ctx.Settings.SetGeminiKey(null);
        _ctx.Settings.Data.LastInteractionId = "";
        HasKey = false; Models.Clear(); KeyMessage = "Anahtar silindi.";
    }

    [RelayCommand]
    private async Task Send()
    {
        var text = Input.Trim();
        if (text.Length == 0 || Busy) return;
        Input = "";
        Messages.Add(new ChatMessage { IsUser = true, Text = text });
        if (!HasKey)
        {
            Messages.Add(new ChatMessage { Text = "Önce Google AI Studio anahtarınızı ekleyin (aistudio.google.com/apikey)." });
            return;
        }
        Busy = true; Status = "Düşünüyor…";
        _cts = new CancellationTokenSource();
        try
        {
            var answer = await _ctx.Gemini.ChatAsync(text, AiTools.Declarations(), AiTools.SystemPrompt, AiTools.ExecuteAsync,
                s => Application.Current.Dispatcher.BeginInvoke(new Action(() => { Status = s; Messages.Add(new ChatMessage { IsTool = true, Text = s }); })), _cts.Token);
            Messages.Add(new ChatMessage { Text = answer });
        }
        catch (OperationCanceledException) { Messages.Add(new ChatMessage { Text = "İptal edildi." }); }
        catch (Exception ex) { Messages.Add(new ChatMessage { Text = "⚠ " + ex.Message }); }
        finally { Busy = false; Status = ""; }
    }

    [RelayCommand] private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void Clear()
    {
        Messages.Clear();
        _ctx.Gemini.ResetConversation();
    }

    [RelayCommand]
    private async Task Quick(string prompt)
    {
        Input = prompt;
        await Send();
    }
}
