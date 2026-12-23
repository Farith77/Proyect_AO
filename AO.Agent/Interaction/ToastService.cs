using System;
using System.Windows.Forms;
using AO.Core.Wallet;

namespace AO.Agent.Interaction;

/// <summary>
/// Servicio de notificaciones nativas del sistema operativo (RF-07):
/// Despliega alertas preventivas (5/3/1 min), entrada a modo sobregiro y ejecución de bloqueo.
/// </summary>
public sealed class ToastService
{
    private NotifyIcon? _notifyIcon;
    private Control? _invokerControl;

    /// <summary>
    /// Evento disparado cuando se alcanza una alerta crítica (5 min o 1 min) y el sobregiro está disponible,
    /// permitiendo ofrecer al estudiante el diálogo de solicitud de sobregiro (RF-06).
    /// </summary>
    public event Action? OnOfferOverdraftPrompt;

    public void AttachNotifyIcon(NotifyIcon notifyIcon, Control? invokerControl = null)
    {
        _notifyIcon = notifyIcon;
        _invokerControl = invokerControl;
    }

    public void NotifyWalletAlert(
        WalletAlertType alertType,
        string processName,
        double penaltyFactorP,
        double maxOverdraftSeconds,
        bool canRequestOverdraft)
    {
        if (alertType == WalletAlertType.None) return;

        (string title, string message, ToolTipIcon icon) = alertType switch
        {
            WalletAlertType.Warning5MinutesLeft => (
                "Autorregulador AO — Aviso de 5 minutos",
                $"Restan 5:00 min de saldo para {processName}. {(canRequestOverdraft ? "Puedes activar un préstamo de sobregiro desde el icono de bandeja." : "Ve preparando el cierre de tu sesión.")}",
                ToolTipIcon.Warning),

            WalletAlertType.Warning3MinutesLeft => (
                "Autorregulador AO — Quedan 3 minutos",
                $"Restan 3:00 min de saldo disponible para {processName}. Guarda tus avances.",
                ToolTipIcon.Warning),

            WalletAlertType.Warning1MinuteLeft => (
                "Autorregulador AO — ¡Último minuto!",
                $"Queda menos de 1:00 min de saldo antes del cierre automático de {processName}.",
                ToolTipIcon.Warning),

            WalletAlertType.EnteredOverdraft => (
                "Autorregulador AO — Modo Sobregiro Activo",
                $"Estás usando crédito de emergencia (tope {maxOverdraftSeconds / 60:F0} min). Penalización activa: {penaltyFactorP:F1}x en deuda de estudio.",
                ToolTipIcon.Info),

            WalletAlertType.BlockedBalanceExhausted => (
                "Autorregulador AO — Saldo Agotado (00:00)",
                $"Se cerró {processName} por agotamiento de saldo. Usa herramientas productivas (WHITE) para recargar tiempo.",
                ToolTipIcon.Error),

            WalletAlertType.BlockedOverdraftExhausted => (
                "Autorregulador AO — Tope de Deuda Alcanzado",
                $"Alcanzaste el límite máximo de sobregiro (-{maxOverdraftSeconds / 60:F0} min). Se bloqueó {processName} hasta saldar la deuda.",
                ToolTipIcon.Error),

            WalletAlertType.BlockedRedContent => (
                "Autorregulador AO — Bloqueo de Seguridad (RED)",
                $"El recurso en {processName} está vetado por política de seguridad.",
                ToolTipIcon.Error),

            _ => (string.Empty, string.Empty, ToolTipIcon.None)
        };

        if (string.IsNullOrEmpty(title)) return;

        ShowToast(title, message, icon);

        if (canRequestOverdraft && alertType == WalletAlertType.Warning1MinuteLeft)
        {
            OnOfferOverdraftPrompt?.Invoke();
        }
    }

    public void ShowToast(string title, string message, ToolTipIcon icon = ToolTipIcon.Info, int timeoutMs = 4500)
    {
        if (_notifyIcon == null)
        {
            Console.WriteLine($"[TOAST] {title}: {message}");
            return;
        }

        void Display()
        {
            try
            {
                _notifyIcon.ShowBalloonTip(timeoutMs, title, message, icon);
            }
            catch
            {
                // Ignorar si el shell de Windows no está disponible temporalmente
            }
        }

        if (_invokerControl != null && _invokerControl.IsHandleCreated && _invokerControl.InvokeRequired)
        {
            _invokerControl.BeginInvoke(Display);
        }
        else
        {
            Display();
        }
    }
}
