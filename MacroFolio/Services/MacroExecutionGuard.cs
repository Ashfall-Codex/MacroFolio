using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using MacroFolio.Localization;

namespace MacroFolio.Services;
public sealed unsafe class MacroExecutionGuard : IDisposable
{
    private delegate void ExecuteMacroDelegate(RaptureShellModule* thisPtr, RaptureMacroModule.Macro* macro);

    private const double MessageCooldownSeconds = 2.0;

    private readonly Hook<ExecuteMacroDelegate>? hook;
    private readonly MacroService macroService;
    private readonly MacroLibrary library;
    private readonly NextMacroCommand nextMacro;
    private readonly IChatGui chat;
    private DateTime lastMessage = DateTime.MinValue;

    public MacroExecutionGuard(IGameInteropProvider interop, MacroService macroService, MacroLibrary library, NextMacroCommand nextMacro, IChatGui chat)
    {
        this.macroService = macroService;
        this.library = library;
        this.nextMacro = nextMacro;
        this.chat = chat;

        try
        {
            hook = interop.HookFromAddress<ExecuteMacroDelegate>(
                RaptureShellModule.MemberFunctionPointers.ExecuteMacro,
                ExecuteMacroDetour);
            hook.Enable();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to hook RaptureShellModule.ExecuteMacro; hotbar macro guard disabled.");
            hook = null;
        }
    }

    private void ExecuteMacroDetour(RaptureShellModule* thisPtr, RaptureMacroModule.Macro* macro)
    {
        bool block;
        try
        {
            block = ShouldBlock(macro);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Macro guard check failed; letting the macro run.");
            block = false;
        }

        if (block)
        {
            NotifyBlocked();
            return;
        }

        try
        {
            TrackForChaining(thisPtr, macro);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Failed to track the macro for /nextmacro; letting the macro run.");
        }

        hook!.Original(thisPtr, macro);
    }

    private void TrackForChaining(RaptureShellModule* shell, RaptureMacroModule.Macro* macro)
    {
        if (shell->MacroLocked) return;
        nextMacro.OnMacroStarting(macroService.TryLocate(macro, out var set, out var slot) ? (set, slot) : null);
    }

    private bool ShouldBlock(RaptureMacroModule.Macro* macro)
    {
        if (!AutomationGuard.IsInRestrictedInstance()) return false;
        if (!macroService.TryLocate(macro, out var set, out var slot)) return false;

        var game = macroService.ReadSlot(set, slot);
        if (!game.Lines.Any(AutomationGuard.IsRestrictedMacroLine)) return false;

        return library.IsMacroFolioMacro(set, slot, game);
    }

    // Holding a hotbar key can fire the macro repeatedly: one message is enough.
    private void NotifyBlocked()
    {
        var now = DateTime.UtcNow;
        if ((now - lastMessage).TotalSeconds < MessageCooldownSeconds) return;
        lastMessage = now;
        chat.PrintError(Loc.Get("Guard.MacroBlocked"), Constants.PluginName);
    }

    public void Dispose()
    {
        hook?.Disable();
        hook?.Dispose();
    }
}
