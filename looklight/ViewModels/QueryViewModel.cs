using System.Collections;
using System.ComponentModel;
using looklight.Services.Interfaces;
using Prism.Commands;
using Prism.Mvvm;

namespace looklight.ViewModels;

/// <summary>
/// 一次「输入 → 查历史 → 调模型 → 存历史」的完整流程，各标签页共用。
/// 子类只用交代自己的文案、输入上限、历史归属和真正发请求的那一步。
/// </summary>
public abstract class QueryViewModel : BindableBase, INotifyDataErrorInfo
{
    private readonly IConfigService _configService;
    private readonly IHistoryService _history;
    private readonly Dictionary<string, string> _errors = new();

    private string _inputText = "";
    private string _resultMarkdown = "";
    private string _statusText = "就绪";
    private bool _isBusy;

    protected QueryViewModel(IConfigService configService, IHistoryService history)
    {
        _configService = configService;
        _history = history;

        QueryCommand = new DelegateCommand(
            async () => await QueryAsync(),
            () => !IsBusy)
            .ObservesProperty(() => IsBusy);
    }

    /// <summary>前置条件不满足（比如还没填 API Key）时触发，宿主可以借此把设置面板展开。</summary>
    public event EventHandler? SetupRequired;

    public string InputText
    {
        get => _inputText;
        set
        {
            if (!SetProperty(ref _inputText, value)) return;
            // 用户一动输入就把错误提示收掉，别一直红着
            SetValidationError(nameof(InputText), null);
        }
    }

    public string ResultMarkdown
    {
        get => _resultMarkdown;
        set
        {
            if (SetProperty(ref _resultMarkdown, value))
                RaisePropertyChanged(nameof(HasResult));
        }
    }

    /// <summary>结果区是否已有内容，视图用它决定要不要显示空状态提示。</summary>
    public bool HasResult => !string.IsNullOrWhiteSpace(ResultMarkdown);

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (SetProperty(ref _statusText, value)) OnStatusChanged();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            RaisePropertyChanged(nameof(QueryButtonText));
            RaisePropertyChanged(nameof(IsNotBusy));
        }
    }

    public string QueryButtonText => IsBusy ? BusyButtonText : IdleButtonText;

    public bool IsNotBusy => !IsBusy;

    public DelegateCommand QueryCommand { get; }

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName)
        => propertyName is not null && _errors.TryGetValue(propertyName, out var error)
            ? new[] { error }
            : Array.Empty<string>();

    /// <summary>按钮平时的文字。</summary>
    protected abstract string IdleButtonText { get; }

    /// <summary>查询进行中按钮的文字。</summary>
    protected abstract string BusyButtonText { get; }

    /// <summary>查询进行中状态栏的文字。</summary>
    protected abstract string BusyStatusText { get; }

    /// <summary>结果存进历史时用的标签页标识。</summary>
    protected abstract QueryScope Scope { get; }

    /// <summary>这个标签页能接受的最大输入长度。</summary>
    protected abstract int MaxInputLength { get; }

    /// <summary>输入为空时的提示。</summary>
    protected virtual string EmptyInputMessage => "请输入要查询的内容";

    /// <summary>
    /// 配置层面的前置条件（比如 ask 页的 AskPattern 没配置好）。不为 null 时本次查询不执行，
    /// 文案直接显示到状态栏。
    /// </summary>
    protected virtual string? ConfigError => null;

    /// <summary>真正取答案的那一步，返回值就是结果区要显示的 Markdown。</summary>
    protected abstract Task<string> FetchAsync(string input, CancellationToken ct);

    /// <summary>查询前的拦截点：返回 true 表示这次输入已经转交给另一个标签页执行，本页不再查询。</summary>
    protected virtual bool TryRedirect(string input) => false;

    /// <summary>
    /// 判断输入是不是单个英文单词：不含空白、只由字母组成，允许词内的连字符和撇号（don't、well-known）。
    /// 含中文、数字、标点或空白的输入都按句子处理。
    /// </summary>
    protected static bool IsSingleWord(string input)
    {
        if (input.Length == 0 || !IsWordLetter(input[0]) || !IsWordLetter(input[^1])) return false;

        for (var i = 1; i < input.Length - 1; i++)
        {
            if (IsWordLetter(input[i]) || input[i] is '\'' or '’' or '-') continue;
            return false;
        }

        return true;
    }

    /// <summary>输入里是否包含中文字符（基本区 + 扩展 A 区）；含中文的输入不跨页转交。</summary>
    protected static bool ContainsChinese(string input)
    {
        foreach (var c in input)
        {
            if (c is >= '\u3400' and <= '\u4dbf' or >= '\u4e00' and <= '\u9fff')
                return true;
        }

        return false;
    }

    private static bool IsWordLetter(char c) => char.IsLetter(c) && c is not (>= '\u3400' and <= '\u9fff');

    /// <summary>查询正式执行前调用（校验已通过、查历史之前），ask 页用来累计模板使用次数。</summary>
    protected virtual Task OnQueryStartedAsync(string input) => Task.CompletedTask;

    /// <summary>同一标签页内再区分历史归属的标识（ask 页按所选模板区分），null 表示不区分。</summary>
    protected virtual string? HistoryDiscriminator => null;

    /// <summary>状态文案变化后的扩展点（宿主可以借此同步窗口底部的状态栏）。</summary>
    protected virtual void OnStatusChanged()
    {
    }

    /// <summary>设置/清除某个属性的校验错误；error 为 null 表示清除。</summary>
    protected void SetValidationError(string propertyName, string? error)
    {
        var had = _errors.ContainsKey(propertyName);
        if (string.IsNullOrEmpty(error))
        {
            if (!had) return;
            _errors.Remove(propertyName);
        }
        else
        {
            if (had && _errors[propertyName] == error) return;
            _errors[propertyName] = error;
        }

        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
    }

    private async Task QueryAsync()
    {
        if (IsBusy) return;

        if (string.IsNullOrWhiteSpace(_configService.Config.ApiKey))
        {
            SetupRequired?.Invoke(this, EventArgs.Empty);
            StatusText = "请先填写 API Key";
            return;
        }

        var input = InputText.Trim();
        if (input.Length == 0)
        {
            SetValidationError(nameof(InputText), EmptyInputMessage);
            StatusText = EmptyInputMessage;
            return;
        }

        if (input.Length > MaxInputLength)
        {
            SetValidationError(nameof(InputText), $"输入过长，请控制在 {MaxInputLength} 个字符以内");
            StatusText = "输入过长";
            return;
        }

        SetValidationError(nameof(InputText), null);

        // 输入不属于本页（ask 页收到单词、word 页收到句子）时转交给另一个标签页
        if (TryRedirect(input)) return;

        if (ConfigError is { } configError)
        {
            StatusText = configError;
            return;
        }

        IsBusy = true;
        StatusText = BusyStatusText;
        ResultMarkdown = "";

        try
        {
            await OnQueryStartedAsync(input);

            // 先看本地历史：命中就直接用，不上网也不消耗 token
            var model = _configService.Config.Model;
            var discriminator = HistoryDiscriminator;
            if (await _history.FindAsync(input, model, Scope, discriminator) is { } cached)
            {
                ResultMarkdown = cached.Result;
                StatusText = DescribeHistory(cached);
                return;
            }

            ResultMarkdown = await FetchAsync(input, CancellationToken.None);
            StatusText = "完成";

            await _history.SaveAsync(input, model, Scope, ResultMarkdown, discriminator);
        }
        catch (Exception ex)
        {
            ResultMarkdown = $"查询失败：{ex.Message}";
            StatusText = "查询失败";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>让用户看得出这条结果是历史记录而不是刚查的。</summary>
    private static string DescribeHistory(HistoryHit hit)
        => hit.SavedAt == DateTimeOffset.MinValue
            ? "来自历史记录"
            : $"来自历史记录（{hit.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm}）";
}
