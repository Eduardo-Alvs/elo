namespace AcessoRemoto.Services;

/// <summary>Uma tela da lista da direita: "Todas as abas", o Histórico (Group = null) ou a aba de um cliente.</summary>
public readonly record struct TabView(bool Overview, string? Group, string? Branch = null);

/// <summary>
/// Voltar e avançar entre as abas visitadas, como num navegador:
/// abrir uma aba nova guarda a anterior em "voltar" e esvazia "avançar".
/// </summary>
public sealed class TabNavigation
{
    private const int Limit = 50;
    private readonly List<TabView> _back = new();
    private readonly List<TabView> _forward = new();
    private TabView _current;
    private bool _started;

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Chamado sempre que a tela muda; voltar/avançar já deixam a nova tela como atual.</summary>
    public void Observe(TabView now)
    {
        if (!_started) { _current = now; _started = true; return; }
        if (Same(now, _current)) return;
        _back.Add(_current);
        if (_back.Count > Limit) _back.RemoveAt(0);
        _forward.Clear();
        _current = now;
    }

    public TabView? Back() => Move(_back, _forward);

    public TabView? Forward() => Move(_forward, _back);

    private TabView? Move(List<TabView> from, List<TabView> to)
    {
        if (from.Count == 0) return null;
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(_current);
        _current = target;
        return target;
    }

    /// <summary>Tira as abas que não existem mais (excluídas) e repetições seguidas.</summary>
    public void Prune(Func<TabView, bool> exists)
    {
        Clean(_back, exists);
        Clean(_forward, exists);
        while (_back.Count > 0 && Same(_back[^1], _current)) _back.RemoveAt(_back.Count - 1);
        while (_forward.Count > 0 && Same(_forward[^1], _current)) _forward.RemoveAt(_forward.Count - 1);
    }

    private static void Clean(List<TabView> list, Func<TabView, bool> exists)
    {
        list.RemoveAll(v => !exists(v));
        for (int i = list.Count - 1; i > 0; i--)
            if (Same(list[i], list[i - 1])) list.RemoveAt(i);
    }

    /// <summary>Acompanha a renomeação de uma aba.</summary>
    public void Rename(string oldName, string newName)
    {
        TabView Map(TabView v) => string.Equals(v.Group, oldName, StringComparison.OrdinalIgnoreCase) ? v with { Group = newName } : v;
        Apply(Map);
    }

    /// <summary>Filial renomeada (ou removida, com newName null) dentro da aba.</summary>
    public void RenameBranch(string group, string oldName, string? newName)
    {
        TabView Map(TabView v) => string.Equals(v.Group, group, StringComparison.OrdinalIgnoreCase) &&
                                  string.Equals(v.Branch, oldName, StringComparison.OrdinalIgnoreCase) ? v with { Branch = newName } : v;
        Apply(Map);
        Prune(_ => true);
    }

    private void Apply(Func<TabView, TabView> Map)
    {
        for (int i = 0; i < _back.Count; i++) _back[i] = Map(_back[i]);
        for (int i = 0; i < _forward.Count; i++) _forward[i] = Map(_forward[i]);
        _current = Map(_current);
    }

    private static bool Same(TabView a, TabView b) =>
        a.Overview == b.Overview && string.Equals(a.Group, b.Group, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Branch, b.Branch, StringComparison.OrdinalIgnoreCase);
}
