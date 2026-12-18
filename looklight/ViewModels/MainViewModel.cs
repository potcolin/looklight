using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using looklight.Services.Interfaces;
using Prism.Commands;

namespace looklight.ViewModels;

public class MainViewModel : QueryViewModel
{
    /// <summary>纯中文输入判定（基本区 + 扩展 A 区，允许首尾空白）。</summary>
    private static readonly Regex ChineseOnlyRegex =
        new(@"^\s*[\u3400-\u4dbf\u4e00-\u9fff]+\s*$", RegexOptions.Compiled);

    private const string ApiKeyPageUrl = "https://platform.deepseek.com/api_keys";

    /// <summary>查词用不到这么长的输入，挡住误粘贴整篇文章。</summary>
    private const int InputLengthLimit = 500;

    /// <summary>句子也能朗读，但太长的内容不适合整段念出来。</summary>
    private const int MaxSpeakLength = 200;

    /// <summary>标签页索引：0 是查词，1 是句子，2 是按模板提问。底部状态栏跟着当前页切换。</summary>
    private const int WordTabIndex = 0;

    private const int SentenceTabIndex = 1;

    private const int AskTabIndex = 2;

    /// <summary>历史下拉最多列出的条数。</summary>
    private const int HistorySearchLimit = 10;

    /// <summary>输入停顿多久后才查历史，避免每个按键都开一次数据库连接。</summary>
    private static readonly TimeSpan HistorySearchDelay = TimeSpan.FromMilliseconds(120);

    private readonly IDeepSeekClient _client;
    private readonly IConfigService _configService;
    private readonly IStartupService _startupService;
    private readonly IPronunciationService _pronunciation;
    private readonly IHistoryService _history;

    private string _apiKeyInput = "";
    private bool _isPreparingAudio;
    private bool _isTopMost = true;
    private bool _isAutoStartEnabled;
    private bool _isHistoryListVisible;
    private bool _suppressHistorySearch;
    private int _activeTabIndex;
    private CancellationTokenSource? _historySearchCancellation;

    /// <summary>设置面板里待保存的 API Key（保存成功后立即清空）。</summary>
    public string ApiKeyInput
    {
        get => _apiKeyInput;
        set
        {
            if (!SetProperty(ref _apiKeyInput, value)) return;
            SetValidationError(nameof(ApiKeyInput), null);
        }
    }

    /// <summary>首次启动时是否还没配置 API Key，主窗口据此自动弹出设置对话框。</summary>
    public bool NeedsApiKeySetup { get; }

    /// <summary>主窗口是否置顶显示（默认开启），由应用栏的图钉按钮切换。</summary>
    public bool IsTopMost
    {
        get => _isTopMost;
        set => SetProperty(ref _isTopMost, value);
    }

    /// <summary>
    /// 开机自启动开关：改动直接落到 HKCU 的 Run 注册表项，成功后再记进 settings.json。
    /// 写注册表失败时把开关拨回去，避免界面显示成已生效。
    /// </summary>
    public bool IsAutoStartEnabled
    {
        get => _isAutoStartEnabled;
        set
        {
            if (_isAutoStartEnabled == value) return;

            try
            {
                _startupService.SetEnabled(value);
                SetProperty(ref _isAutoStartEnabled, value);
                StatusText = value ? "已开启开机自启动" : "已关闭开机自启动";
            }
            catch (Exception ex)
            {
                RaisePropertyChanged();
                StatusText = $"设置开机自启动失败：{ex.Message}";
            }
        }
    }

    /// <summary>正在下载/启动发音，期间先挡住连点。</summary>
    public bool IsPreparingAudio
    {
        get => _isPreparingAudio;
        private set => SetProperty(ref _isPreparingAudio, value);
    }

    /// <summary>句子标签页自己的 ViewModel，界面按 Sentence.xxx 绑定。</summary>
    public SentenceViewModel Sentence { get; }

    /// <summary>按模板提问标签页自己的 ViewModel，界面按 Ask.xxx 绑定。</summary>
    public AskViewModel Ask { get; }

    /// <summary>程序版本号，取自程序集；打包时 package.ps1 通过 -p:Version 写入 x.y.z.b。</summary>
    public string AppVersion { get; } = typeof(MainViewModel).Assembly.GetName().Version?.ToString() ?? "";

    /// <summary>输入框下方显示的、与当前输入匹配的历史查词记录。</summary>
    public ObservableCollection<HistoryItem> HistoryItems { get; } = new();

    /// <summary>历史列表是否展开；没有匹配项或开始查询时收起。</summary>
    public bool IsHistoryListVisible
    {
        get => _isHistoryListVisible;
        private set => SetProperty(ref _isHistoryListVisible, value);
    }

    /// <summary>当前显示的标签页，和 TabControl 双向绑定。</summary>
    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (SetProperty(ref _activeTabIndex, value))
                RaisePropertyChanged(nameof(CurrentStatusText));
        }
    }

    /// <summary>底部状态栏显示当前标签页自己的状态，切页时跟着换。</summary>
    public string CurrentStatusText => ActiveTabIndex switch
    {
        SentenceTabIndex => Sentence.StatusText,
        AskTabIndex => Ask.StatusText,
        _ => StatusText
    };

    /// <summary>请求打开设置对话框（右上角齿轮，或某页发现没配 API Key 时）。</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>API Key 保存成功，设置对话框据此关闭。</summary>
    public event EventHandler? ApiKeySaved;

    public DelegateCommand SaveApiKeyCommand { get; }
    public DelegateCommand OpenSettingsCommand { get; }
    public DelegateCommand ToggleTopMostCommand { get; }
    public DelegateCommand OpenApiKeyPageCommand { get; }
    public DelegateCommand PlayBritishCommand { get; }
    public DelegateCommand PlayAmericanCommand { get; }
    public DelegateCommand SwitchTabCommand { get; }
    public DelegateCommand<HistoryItem> SelectHistoryCommand { get; }

    protected override string IdleButtonText => "查询";

    protected override string BusyButtonText => "查询中…";

    protected override string BusyStatusText => "正在查询…";

    protected override QueryScope Scope => QueryScope.Word;

    protected override int MaxInputLength => InputLengthLimit;

    public MainViewModel(IConfigService configService, IDeepSeekClient client, IStartupService startupService,
        IPronunciationService pronunciation, IHistoryService history, SentenceViewModel sentence, AskViewModel ask)
        : base(configService, history)
    {
        _configService = configService;
        _client = client;
        _startupService = startupService;
        _pronunciation = pronunciation;
        _history = history;
        Sentence = sentence;
        Ask = ask;

        // 以注册表为准：用户可能在外部删掉了启动项
        _isAutoStartEnabled = startupService.IsEnabled;

        PlayBritishCommand = new DelegateCommand(
            async () => await PlayAsync(Accent.British),
            CanPlay)
            .ObservesProperty(() => InputText)
            .ObservesProperty(() => IsPreparingAudio);

        PlayAmericanCommand = new DelegateCommand(
            async () => await PlayAsync(Accent.American),
            CanPlay)
            .ObservesProperty(() => InputText)
            .ObservesProperty(() => IsPreparingAudio);

        SaveApiKeyCommand = new DelegateCommand(SaveApiKey);
        OpenSettingsCommand = new DelegateCommand(RequestSettings);
        ToggleTopMostCommand = new DelegateCommand(() => IsTopMost = !IsTopMost);
        OpenApiKeyPageCommand = new DelegateCommand(OpenApiKeyPage);
        SelectHistoryCommand = new DelegateCommand<HistoryItem>(SelectHistory);

        // Ctrl+Tab 依次轮换三个标签页（WPF 自带的切页在自定义模板上会抛异常）
        SwitchTabCommand = new DelegateCommand(() => ActiveTabIndex = ActiveTabIndex switch
        {
            WordTabIndex => SentenceTabIndex,
            SentenceTabIndex => AskTabIndex,
            _ => WordTabIndex
        });

        // 三个标签页共用一张设置面板：哪一页发现没 Key 都把它展开
        SetupRequired += OnSetupRequired;
        Sentence.SetupRequired += OnSetupRequired;
        Sentence.PropertyChanged += OnChildPropertyChanged;
        Ask.SetupRequired += OnSetupRequired;
        Ask.PropertyChanged += OnChildPropertyChanged;

        // 句子页收到一个单词时不分析句子，搬到查词页去查词
        Sentence.WordInputHandler = TreatAsWord;

        // 查词页输入实时联动历史列表；开始查询（忙碌）时收起列表
        PropertyChanged += OnMainPropertyChanged;

        // 音频开始播放后 MediaPlayer 才可能报解码错误，这里统一接到状态栏
        pronunciation.PlaybackFailed += message => StatusText = $"播放发音失败：{message}";

        // 没有 Key 时主窗口显示后自动弹出设置对话框，省得用户对着"未配置"发呆却找不到入口
        NeedsApiKeySetup = string.IsNullOrWhiteSpace(configService.Config.ApiKey);
        StatusText = NeedsApiKeySetup ? "尚未配置 API Key，请点击右上角设置填写" : "就绪";

        // 异步从数据库加载 ask 页的提问模板，不阻塞启动
        _ = Ask.LoadPatternsAsync();
    }

    protected override Task<string> FetchAsync(string input, CancellationToken ct)
        => _client.QueryAsync(input, ChineseOnlyRegex.IsMatch(input), ct);

    /// <summary>状态栏文案变化后，若正在看查词页，底部状态栏要跟着刷新。</summary>
    protected override void OnStatusChanged()
        => RaisePropertyChanged(nameof(CurrentStatusText));

    private void OnSetupRequired(object? sender, EventArgs e) => RequestSettings();

    private void RequestSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// 句子页输入的是单个单词时接管：把词搬到查词页、切过去并立刻查词，
    /// 句子页据此跳过自己那次句子分析。返回 true 表示已经接管。
    /// </summary>
    private bool TreatAsWord(string word)
    {
        // 词已经搬去查词页，句子页留个空框，免得两页同时显示同一个词
        Sentence.InputText = "";
        InputText = word;
        ActiveTabIndex = WordTabIndex;

        // 查词页正在查时不再插队：词已经填好，那一轮结束后按回车即可再查
        if (QueryCommand.CanExecute())
            QueryCommand.Execute();

        return true;
    }

    private void OnChildPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QueryViewModel.StatusText))
            RaisePropertyChanged(nameof(CurrentStatusText));
    }

    private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InputText))
            RefreshHistorySearch();
        else if (e.PropertyName == nameof(IsBusy) && IsBusy)
            HideHistory();
    }

    /// <summary>输入变化后取消上一次搜索，稍等片刻再按当前输入查历史。</summary>
    private void RefreshHistorySearch()
    {
        if (_suppressHistorySearch) return;

        CancelHistorySearch();
        var query = InputText.Trim();
        if (query.Length == 0 || IsBusy)
        {
            HideHistory();
            return;
        }

        var cts = new CancellationTokenSource();
        _historySearchCancellation = cts;
        _ = SearchHistoryAsync(query, cts);
    }

    private async Task SearchHistoryAsync(string query, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(HistorySearchDelay, cts.Token);
            var entries = await _history.SearchAsync(
                query, _configService.Config.Model, QueryScope.Word, HistorySearchLimit, cts.Token);

            // 等结果期间输入可能已经变了，只采用最后一次搜索的结果
            if (cts.Token.IsCancellationRequested || !ReferenceEquals(_historySearchCancellation, cts)) return;

            HistoryItems.Clear();
            foreach (var entry in entries)
                HistoryItems.Add(new HistoryItem(entry.Input, FormatSavedAt(entry.SavedAt)));

            IsHistoryListVisible = HistoryItems.Count > 0;
        }
        catch (OperationCanceledException)
        {
            // 被下一次输入或查询取消，保持现状
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"搜索查询历史失败: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_historySearchCancellation, cts))
                _historySearchCancellation = null;
            cts.Dispose();
        }
    }

    /// <summary>点击历史项：把输入填回输入框并立即显示这条历史的结果。</summary>
    private void SelectHistory(HistoryItem item)
    {
        HideHistory();

        // 填回输入框本身会触发实时搜索，这里挡掉，避免刚选完列表又弹出来
        _suppressHistorySearch = true;
        try
        {
            InputText = item.Input;
        }
        finally
        {
            _suppressHistorySearch = false;
        }

        if (QueryCommand.CanExecute())
            QueryCommand.Execute();
    }

    private void CancelHistorySearch()
    {
        _historySearchCancellation?.Cancel();
        _historySearchCancellation = null;
    }

    private void HideHistory()
    {
        CancelHistorySearch();
        HistoryItems.Clear();
        IsHistoryListVisible = false;
    }

    private static string FormatSavedAt(DateTimeOffset savedAt)
        => savedAt == DateTimeOffset.MinValue
            ? ""
            : savedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    /// <summary>
    /// 只有英文内容才念：纯中文没有英文读音，超长内容也不适合整段朗读。
    /// </summary>
    private bool CanPlay()
    {
        if (IsPreparingAudio) return false;

        var text = InputText.Trim();
        return text.Length is > 0 and <= MaxSpeakLength && !ChineseOnlyRegex.IsMatch(text);
    }

    private async Task PlayAsync(Accent accent)
    {
        if (!CanPlay()) return;

        var text = InputText.Trim();
        var accentName = accent == Accent.British ? "英音" : "美音";

        IsPreparingAudio = true;
        StatusText = $"正在载入{accentName}…";

        try
        {
            await _pronunciation.PlayAsync(text, accent);
            StatusText = $"播放{accentName}";
        }
        catch (OperationCanceledException)
        {
            // 被下一次点击取消了，不算错误
        }
        catch (Exception ex)
        {
            StatusText = $"{accentName}播放失败：{ex.Message}";
        }
        finally
        {
            IsPreparingAudio = false;
        }
    }

    private void SaveApiKey()
    {
        var key = ApiKeyInput.Trim();
        if (key.Length == 0)
        {
            SetValidationError(nameof(ApiKeyInput), "请输入 API Key");
            StatusText = "请输入 API Key";
            return;
        }

        try
        {
            _configService.SaveApiKey(key);
            ApiKeyInput = "";
            StatusText = "API Key 已保存";
            ApiKeySaved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            StatusText = $"保存失败：{ex.Message}";
        }
    }

    private void OpenApiKeyPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ApiKeyPageUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"无法打开浏览器：{ex.Message}";
        }
    }
}

/// <summary>历史列表里展示的一条查词记录。</summary>
public sealed record HistoryItem(string Input, string SavedAtText);
