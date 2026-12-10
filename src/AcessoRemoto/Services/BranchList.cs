using AcessoRemoto.Models;

namespace AcessoRemoto.Services;

/// <summary>Filiais (subabas) de cada aba, guardadas em <see cref="AppSettings.Branches"/>.</summary>
public static class BranchList
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    public static IReadOnlyList<string> Get(AppSettings s, string group) =>
        s.Branches.FirstOrDefault(kv => Cmp.Equals(kv.Key, group)).Value ?? (IReadOnlyList<string>)Array.Empty<string>();

    private static List<string> GetOrCreate(AppSettings s, string group)
    {
        var key = s.Branches.Keys.FirstOrDefault(k => Cmp.Equals(k, group));
        if (key != null) return s.Branches[key];
        var list = new List<string>();
        s.Branches[group] = list;
        return list;
    }

    /// <summary>Devolve o nome já cadastrado (mesma grafia) ou cadastra a filial nova no fim.</summary>
    public static string Ensure(AppSettings s, string group, string branch)
    {
        branch = branch.Trim();
        var list = GetOrCreate(s, group);
        var existing = list.FirstOrDefault(b => Cmp.Equals(b, branch));
        if (existing != null) return existing;
        list.Add(branch);
        return branch;
    }

    public static bool Exists(AppSettings s, string group, string branch) => Get(s, group).Contains(branch, Cmp);

    /// <summary>Aba renomeada: as filiais acompanham.</summary>
    public static void RenameGroup(AppSettings s, string oldGroup, string newGroup)
    {
        var key = s.Branches.Keys.FirstOrDefault(k => Cmp.Equals(k, oldGroup));
        if (key == null) return;
        var list = s.Branches[key];
        s.Branches.Remove(key);
        s.Branches[newGroup] = list;
    }

    public static List<string>? RemoveGroup(AppSettings s, string group)
    {
        var key = s.Branches.Keys.FirstOrDefault(k => Cmp.Equals(k, group));
        if (key == null) return null;
        var list = s.Branches[key];
        s.Branches.Remove(key);
        return list;
    }

    public static void Rename(AppSettings s, string group, string oldName, string newName)
    {
        var list = GetOrCreate(s, group);
        int i = list.FindIndex(b => Cmp.Equals(b, oldName));
        if (i >= 0) list[i] = newName.Trim();
    }

    /// <summary>Remove a filial e devolve a posição que ela tinha (para desfazer).</summary>
    public static int Remove(AppSettings s, string group, string branch)
    {
        var list = GetOrCreate(s, group);
        int i = list.FindIndex(b => Cmp.Equals(b, branch));
        if (i >= 0) list.RemoveAt(i);
        return i;
    }

    public static void Insert(AppSettings s, string group, int index, string branch)
    {
        var list = GetOrCreate(s, group);
        if (!list.Contains(branch, Cmp)) list.Insert(Math.Clamp(index, 0, list.Count), branch);
    }
}
