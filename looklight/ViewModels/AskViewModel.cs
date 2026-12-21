using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using looklight.Services;
using looklight.Services.Interfaces;
using Prism.Commands;
using Prism.Mvvm;

namespace looklight.ViewModels;

/// <summary>
/// ask 标签页：提问模板（AskPattern）保存在本地数据库里，在单独的配置弹框（AskPatternDialog）里
/// 新建、编辑、删除；页面上只负责选择当前使用的模板。
/// 查询时把所选模板里的 <see cref="DeepSeekClient.AskPlaceholder"/> 占位符替换成输入内容发给 DeepSeek，
/// 每使用一次就把该模板的使用次数加一。输入校验、历史缓存、结果展示走 <see cref="QueryViewModel"/> 的通用流程。
/// </summary>
public sealed class AskViewModel : QueryViewModel
{
    private const int InputLengthLimit = 500;

    private readonly IDeepSeekClient _client;
    private readonly IAskPatternService _patternService;

    private AskPatternItem? _selectedPattern;
    private AskPatternItem? _editingPattern;
    private string _editorName = "";
    private string _editorPattern = "";

    public AskViewModel(IConfigService configService, IDeepSeekClient client, IHistoryService history,
        IAskPatternService patternService)
        : base(configService, history)
    {
        _client = client;
        _patternService = patternService;

        NewPatternCommand = new DelegateCommand(StartNewPattern);
        SavePatternCommand = new DelegateCommand(async () => await SavePatternAsync());
        DeletePatternCommand = new DelegateCommand(async () => await DeletePatternAsync());
    }

    /// <summary>输入被认成单词时交给宿主的入口：参数是要查的词，返回 true 表示宿主已经接手。</summary>
    public Func<string, bool>? WordInputHandler { get; set; }

    /// <summary>数据库里的全部提问模板，配置弹框的列表绑定它。</summary>
    public ObservableCollection<AskPatternItem> Patterns { get; } = new();

    /// <summary>当前选中的模板，ask 页查询时用的就是它。</summary>
    public AskPatternItem? SelectedPattern
    {
        get => _selectedPattern;
        set => SetProperty(ref _selectedPattern, value);
    }

    /// <summary>配置弹框里正在编辑的模板；null 表示正在新建。</summary>
    public AskPatternItem? EditingPattern
    {
        get => _editingPattern;
        set
        {
            if (!SetProperty(ref _editingPattern, value)) return;
            RaisePropertyChanged(nameof(IsEditingExisting));

            if (value is not null)
            {
                SelectedPattern = value;
                EditorName = value.Name;
                EditorPattern = value.Pattern;
                SetValidationError(nameof(EditorName), null);
                SetValidationError(nameof(EditorPattern), null);
            }
        }
    }

    /// <summary>是否正在编辑已有模板（决定删除按钮是否显示）。</summary>
    public bool IsEditingExisting => _editingPattern is not null;

    /// <summary>编辑区里的模板名称。</summary>
    public string EditorName
    {
        get => _editorName;
        set
        {
            if (!SetProperty(ref _editorName, value)) return;
            SetValidationError(nameof(EditorName), null);
        }
    }

    /// <summary>编辑区里的模板内容。</summary>
    public string EditorPattern
    {
        get => _editorPattern;
        set
        {
            if (!SetProperty(ref _editorPattern, value)) return;
            SetValidationError(nameof(EditorPattern), null);
        }
    }

    public DelegateCommand NewPatternCommand { get; }
    public DelegateCommand SavePatternCommand { get; }
    public DelegateCommand DeletePatternCommand { get; }

    protected override string IdleButtonText => "提问";

    protected override string BusyButtonText => "回答中…";

    protected override string BusyStatusText => "正在等待回答…";

    protected override QueryScope Scope => QueryScope.Ask;

    protected override int MaxInputLength => InputLengthLimit;

    protected override string EmptyInputMessage => "请输入要提问的内容";

    protected override string? ConfigError
    {
        get
        {
            if (SelectedPattern is not { } pattern)
                return "请先选择或新建一个提问模板";
            if (string.IsNullOrWhiteSpace(pattern.Pattern))
                return $"模板「{pattern.Name}」的内容为空，请先编辑模板";
            if (!pattern.Pattern.Contains(DeepSeekClient.AskPlaceholder, StringComparison.Ordinal))
                return $"模板「{pattern.Name}」缺少占位符 {DeepSeekClient.AskPlaceholder}";
            return null;
        }
    }

    /// <summary>不同模板回答不同，历史按模板 Id + 内容哈希区分；改了模板内容旧缓存自动失效。</summary>
    protected override string? HistoryDiscriminator
    {
        get
        {
            if (SelectedPattern is not { } pattern) return null;
            return $"{pattern.Id}-{ShortHash(pattern.Pattern)}";
        }
    }

    /// <summary>从数据库加载全部模板，默认选中第一条。</summary>
    public async Task LoadPatternsAsync()
    {
        try
        {
            var patterns = await _patternService.GetAllAsync();
            Patterns.Clear();
            foreach (var pattern in patterns)
                Patterns.Add(new AskPatternItem(pattern));
            SelectedPattern = Patterns.FirstOrDefault();
        }
        catch (Exception ex)
        {
            StatusText = $"读取提问模板失败：{ex.Message}";
        }
    }

    /// <summary>打开配置弹框前调用：把编辑对象对准当前选中的模板；一条模板都没有时进入新建状态。</summary>
    public void BeginEditing()
    {
        EditingPattern = SelectedPattern ?? Patterns.FirstOrDefault();
        if (EditingPattern is null)
        {
            EditorName = "";
            EditorPattern = "";
        }
        SetValidationError(nameof(EditorName), null);
        SetValidationError(nameof(EditorPattern), null);
    }

    /// <summary>只输入一个英文单词时不做模板提问，交给宿主切到 word 页查词；含中文的留在本页按模板提问。</summary>
    protected override bool TryRedirect(string input)
        => !ContainsChinese(input) && IsSingleWord(input) && WordInputHandler?.Invoke(input) == true;

    protected override Task<string> FetchAsync(string input, CancellationToken ct)
    {
        if (SelectedPattern is not { } pattern)
            throw new InvalidOperationException("尚未选择提问模板。");
        return _client.AskAsync(pattern.Pattern, input, ct);
    }

    protected override async Task OnQueryStartedAsync(string input)
    {
        if (SelectedPattern is not { } pattern) return;

        // 计数失败不能拖垮本次查询
        try
        {
            pattern.UsageCount = await _patternService.IncrementUsageAsync(pattern.Id);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"记录模板使用次数失败: {ex.Message}");
        }
    }

    private void StartNewPattern()
    {
        EditingPattern = null;
        EditorName = "";
        EditorPattern = "";
        SetValidationError(nameof(EditorName), null);
        SetValidationError(nameof(EditorPattern), null);
    }

    private async Task SavePatternAsync()
    {
        var name = EditorName.Trim();
        var pattern = EditorPattern.Trim();

        var hasError = false;
        if (name.Length == 0)
        {
            SetValidationError(nameof(EditorName), "请输入模板名称");
            hasError = true;
        }

        if (pattern.Length == 0)
        {
            SetValidationError(nameof(EditorPattern), "请输入模板内容");
            hasError = true;
        }
        else if (!pattern.Contains(DeepSeekClient.AskPlaceholder, StringComparison.Ordinal))
        {
            SetValidationError(nameof(EditorPattern), $"模板必须包含占位符 {DeepSeekClient.AskPlaceholder}");
            hasError = true;
        }

        if (hasError)
        {
            StatusText = "请先修正模板内容";
            return;
        }

        try
        {
            if (EditingPattern is { } existing)
            {
                await _patternService.UpdateAsync(existing.Id, name, pattern);
                existing.Name = name;
                existing.Pattern = pattern;
                EditorName = name;
                EditorPattern = pattern;
                StatusText = $"模板「{name}」已保存";
            }
            else
            {
                var created = await _patternService.AddAsync(name, pattern);
                var item = new AskPatternItem(created);
                Patterns.Add(item);
                EditingPattern = item;
                SelectedPattern = item;
                StatusText = $"模板「{name}」已创建";
            }
        }
        catch (Exception ex)
        {
            StatusText = $"保存模板失败：{ex.Message}";
        }
    }

    private async Task DeletePatternAsync()
    {
        if (EditingPattern is not { } item) return;

        // 弹框打开时主窗口是禁用的，确认框挂在当前活动窗口（配置弹框）上才能盖在它上面
        var message = $"确定删除模板「{item.Name}」吗？";
        var owner = System.Windows.Application.Current.Windows
            .OfType<System.Windows.Window>()
            .FirstOrDefault(window => window.IsActive);
        var confirm = owner is not null
            ? System.Windows.MessageBox.Show(owner, message, "looklight",
                System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question)
            : System.Windows.MessageBox.Show(message, "looklight",
                System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.OK) return;

        try
        {
            await _patternService.DeleteAsync(item.Id);
            var wasSelected = ReferenceEquals(SelectedPattern, item);
            var previousSelected = SelectedPattern;
            Patterns.Remove(item);
            EditingPattern = Patterns.FirstOrDefault();
            if (wasSelected) SelectedPattern = Patterns.FirstOrDefault();
            else SelectedPattern = previousSelected;
            if (EditingPattern is null)
            {
                EditorName = "";
                EditorPattern = "";
            }
            StatusText = $"模板「{item.Name}」已删除";
        }
        catch (Exception ex)
        {
            StatusText = $"删除模板失败：{ex.Message}";
        }
    }

    private static string ShortHash(string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
}

/// <summary>ask 页下拉框和配置弹框列表里的一项：使用次数变化后界面能跟着刷新。</summary>
public sealed class AskPatternItem : BindableBase
{
    private string _name;
    private string _pattern;
    private int _usageCount;

    public AskPatternItem(AskPattern pattern)
    {
        Id = pattern.Id;
        _name = pattern.Name;
        _pattern = pattern.Pattern;
        _usageCount = pattern.UsageCount;
    }

    public int Id { get; }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public string Pattern
    {
        get => _pattern;
        set => SetProperty(ref _pattern, value);
    }

    public int UsageCount
    {
        get => _usageCount;
        set => SetProperty(ref _usageCount, value);
    }
}
