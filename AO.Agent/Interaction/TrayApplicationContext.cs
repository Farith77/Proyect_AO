using System;
using System.Drawing;
using System.Windows.Forms;
using AO.Agent.Workers;
using AO.Core.Models;

namespace AO.Agent.Interaction;

/// <summary>
/// Contexto de aplicación Windows Forms en hilo STA que gestiona el icono en la bandeja del sistema (System Tray),
/// menú de estado en tiempo real de la Billetera de Tiempo y disparadores de Sobregiro/Sincronización.
/// No incluye opción de cierre manual para cumplir ED-05 (Resistencia a Evasión).
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly RegulationWorker _regulationWorker;
    private readonly ToastService _toastService;
    private readonly NotifyIcon _notifyIcon;
    private readonly Control _uiMarshaller;

    private readonly ToolStripMenuItem _lblStatusItem;
    private readonly ToolStripMenuItem _lblBalanceItem;
    private readonly ToolStripMenuItem _lblParamsItem;
    private readonly ToolStripMenuItem _lblWindowItem;
    private readonly ToolStripMenuItem _btnOverdraftItem;
    private readonly ToolStripMenuItem _btnSyncNowItem;
    private readonly ToolStripMenuItem _btnPairingItem;
    private DevicePairingWindow? _pairingWindow;

    public TrayApplicationContext(RegulationWorker regulationWorker, ToastService toastService)
    {
        _regulationWorker = regulationWorker;
        _toastService = toastService;

        // Control oculto para despachar eventos desde el BackgroundService al hilo STA
        _uiMarshaller = new Control();
        _ = _uiMarshaller.Handle;

        _lblStatusItem = new ToolStripMenuItem("Estado: Inicializando...") { Enabled = false };
        _lblBalanceItem = new ToolStripMenuItem("Saldo: 00:00") { Enabled = false };
        _lblParamsItem = new ToolStripMenuItem("Tasa R: 0.5x | Penalización P: 2.0x") { Enabled = false };
        _lblWindowItem = new ToolStripMenuItem("Ventana: ---") { Enabled = false };

        _btnPairingItem = new ToolStripMenuItem(
            _regulationWorker.IsPaired ? "Equipo vinculado ✓" : "Mostrar código de vinculación")
        {
            Enabled = !_regulationWorker.IsPaired
        };
        _btnPairingItem.Click += (_, _) => ShowPairingWindow(_regulationWorker.CurrentPairingCode ?? "");

        _btnOverdraftItem = new ToolStripMenuItem("Solicitar Sobregiro de Emergencia");
        _btnOverdraftItem.Click += (_, _) => OpenOverdraftDialog();

        _btnSyncNowItem = new ToolStripMenuItem("Sincronizar con Servidor Ahora");
        _btnSyncNowItem.Click += async (_, _) => await _regulationWorker.TriggerImmediateSyncAsync();

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.Add(new ToolStripMenuItem("Autorregulador de Ocio") { Enabled = false });
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_btnPairingItem);
        contextMenu.Items.Add(_lblStatusItem);
        contextMenu.Items.Add(_lblBalanceItem);
        contextMenu.Items.Add(_lblParamsItem);
        contextMenu.Items.Add(_lblWindowItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_btnOverdraftItem);
        contextMenu.Items.Add(_btnSyncNowItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = "Autorregulador AO — Iniciando...",
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenOverdraftDialog();

        _toastService.AttachNotifyIcon(_notifyIcon, _uiMarshaller);
        _toastService.OnOfferOverdraftPrompt += () =>
        {
            if (_uiMarshaller.IsHandleCreated)
            {
                _uiMarshaller.BeginInvoke(OpenOverdraftDialog);
            }
        };

        _regulationWorker.OnStateUpdated += HandleStateUpdated;
        _regulationWorker.OnPairingCodeReady += code =>
        {
            if (_uiMarshaller.IsHandleCreated)
            {
                _uiMarshaller.BeginInvoke(() => ShowPairingWindow(code));
            }
        };
        _regulationWorker.OnDevicePaired += profile =>
        {
            if (_uiMarshaller.IsHandleCreated)
            {
                _uiMarshaller.BeginInvoke(() =>
                {
                    _btnPairingItem.Text = $"Vinculado: {profile} ✓";
                    _btnPairingItem.Enabled = false;
                    _pairingWindow?.MarkApprovedAndClose(profile);
                    _toastService.ShowToast("Equipo vinculado", $"Esta computadora fue vinculada al perfil '{profile}'.");
                });
            }
        };
    }

    private void ShowPairingWindow(string code)
    {
        if (string.IsNullOrWhiteSpace(code) && _regulationWorker.IsPaired) return;

        if (_pairingWindow == null || _pairingWindow.IsDisposed)
        {
            _pairingWindow = new DevicePairingWindow(code);
        }
        else if (!string.IsNullOrWhiteSpace(code))
        {
            _pairingWindow.UpdatePairingCode(code);
            _pairingWindow.UpdateStatus("Esperando aprobación del Tutor...");
        }

        _btnPairingItem.Text = string.IsNullOrWhiteSpace(code)
            ? "Mostrar código de vinculación"
            : $"Vincular PC ({code})";
        _btnPairingItem.Enabled = true;

        if (!_pairingWindow.Visible)
        {
            _pairingWindow.Show();
        }
        _pairingWindow.BringToFront();
    }

    private void HandleStateUpdated(WalletState state, ListColor activeColor, string processName)
    {
        if (!_uiMarshaller.IsHandleCreated) return;

        _uiMarshaller.BeginInvoke(() =>
        {
            string formattedBalance = FormatBalance(state.BalanceSeconds);
            string statusText = state.Status switch
            {
                WalletStatus.Accumulating => "ACUMULANDO (Estudio / WHITE)",
                WalletStatus.Consuming => "CONSUMIENDO (Ocio / BLACK)",
                WalletStatus.GraceAlert => "ALERTA DE SALDO BAJO (BLACK)",
                WalletStatus.OverdraftDebt => "EN SOBREGIRO / DEUDA ACTIVA",
                WalletStatus.Blocked => "BLOQUEADO (Enforcement)",
                WalletStatus.InactiveAfk => "PAUSADO (Usuario AFK)",
                _ => "NEUTRO (Soporte / YELLOW)"
            };

            _lblStatusItem.Text = $"Estado: {statusText}";
            _lblBalanceItem.Text = state.BalanceSeconds < 0
                ? $"Deuda Pendiente: {formattedBalance} (Tope -{state.MaxOverdraftSeconds / 60:F0}:00)"
                : $"Saldo Disponible: {formattedBalance}";
            _lblParamsItem.Text = $"Tasa R: {state.ConversionRateR:F2}x | Penalización P: {state.PenaltyFactorP:F1}x";
            _lblWindowItem.Text = $"Foco: {processName} [{activeColor}]";

            bool canAskOverdraft = state.IsOverdraftEnabledByTutor &&
                                   !state.IsOverdraftActiveByStudent &&
                                   state.BalanceSeconds > -state.MaxOverdraftSeconds;
            _btnOverdraftItem.Enabled = canAskOverdraft;
            _btnOverdraftItem.Text = state.IsOverdraftActiveByStudent
                ? "Sobregiro Activo en esta sesión"
                : (state.IsOverdraftEnabledByTutor ? "Solicitar Sobregiro de Emergencia (RF-06)" : "Sobregiro deshabilitado por el Tutor");

            string tooltip = $"AO [{activeColor}] | Saldo: {formattedBalance} | {statusText}";
            _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        });
    }

    private void OpenOverdraftDialog()
    {
        WalletState snapshot = _regulationWorker.GetCurrentWalletStateSnapshot();
        OverdraftPrompt.ShowPromptIfNotOpen(snapshot, () =>
        {
            if (_regulationWorker.ActivateStudentOverdraft())
            {
                _toastService.ShowToast(
                    "Autorregulador AO — Sobregiro Activado",
                    $"Préstamo de emergencia habilitado (Factor P={snapshot.PenaltyFactorP:F1}x). Recuerda que se descontará de tu próximo estudio.",
                    ToolTipIcon.Info);
            }
        });
    }

    private static string FormatBalance(double seconds)
    {
        string sign = seconds < 0 ? "-" : "";
        TimeSpan ts = TimeSpan.FromSeconds(Math.Abs(seconds));
        return ts.TotalHours >= 1
            ? $"{sign}{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{sign}{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _regulationWorker.OnStateUpdated -= HandleStateUpdated;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _uiMarshaller.Dispose();
        }
        base.Dispose(disposing);
    }
}
