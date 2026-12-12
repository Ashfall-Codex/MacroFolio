using Dalamud.Game.Command;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using MacroFolio.Localization;

namespace MacroFolio.Services;

public sealed unsafe class NextMacroCommand : IDisposable
{
    // Grace period after a macro ends, during which its last line can still chain.
    private const float ForgetAfterSeconds = 2f;
    private const string DownArgument = "down";
    private const int DownStep = 10;

    private readonly ICommandManager commands;
    private readonly MacroService macroService;
    private readonly IChatGui chat;

    private (MacroSet Set, int Slot)? lastMacro;
    private float idleSeconds;
    private bool registered;

    public NextMacroCommand(ICommandManager commands, MacroService macroService, IChatGui chat)
    {
        this.commands = commands;
        this.macroService = macroService;
        this.chat = chat;
    }
    
    public void OnMacroStarting((MacroSet Set, int Slot)? macro)
    {
        lastMacro = macro;
        idleSeconds = 0f;
        EnsureRegistered();
    }
    
    public void Tick(float deltaSeconds)
    {
        if (lastMacro is null) return;

        var shell = RaptureShellModule.Instance();
        if (shell is null || shell->MacroCurrentLine >= 0)
        {
            idleSeconds = 0f;
            return;
        }

        idleSeconds += deltaSeconds;
        if (idleSeconds > ForgetAfterSeconds) lastMacro = null;
    }

    private void EnsureRegistered()
    {
        if (registered || commands.Commands.ContainsKey(Constants.NextMacroCommandName)) return;

        registered = commands.AddHandler(Constants.NextMacroCommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = Loc.Get("NextMacro.Help"),
            ShowInHelp = true,
        });

        if (registered)
            Plugin.Log.Information("{Command} registered: no other plugin provides it.", Constants.NextMacroCommandName);
    }

    private void OnCommand(string command, string args)
    {
        try
        {
            Chain(args);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "/nextmacro failed.");
        }
    }

    private void Chain(string args)
    {
        if (lastMacro is not { } current)
        {
            PrintError("NextMacro.NoMacroRunning");
            return;
        }

        var step = args.Trim().Equals(DownArgument, StringComparison.OrdinalIgnoreCase) ? DownStep : 1;
        var next = current.Slot + step;
        if (next >= MacroService.SlotsPerSet)
        {
            PrintError("NextMacro.NoNextSlot");
            return;
        }

        switch (AutomationGuard.Check(macroService.ReadSlot(current.Set, next).Lines))
        {
            case AutomationGuard.Verdict.CombatCommand:
                PrintError("NextMacro.CombatCommand");
                return;
            case AutomationGuard.Verdict.InCombat:
                PrintError("NextMacro.InCombat");
                return;
            case AutomationGuard.Verdict.InInstance:
                PrintError("NextMacro.InInstance");
                return;
        }

        var shell = RaptureShellModule.Instance();
        if (shell is null) return;

        shell->MacroLocked = false;
        macroService.ExecuteSlot(current.Set, next);
    }

    private void PrintError(string key) => chat.PrintError(Loc.Get(key), Constants.PluginName);

    public void Dispose()
    {
        if (!registered) return;
        commands.RemoveHandler(Constants.NextMacroCommandName);
        registered = false;
    }
}
