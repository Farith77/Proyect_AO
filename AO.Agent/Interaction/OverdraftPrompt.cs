using System;
using System.Drawing;
using System.Windows.Forms;
using AO.Core.Models;

namespace AO.Agent.Interaction;

/// <summary>
/// Diálogo nativo de solicitud de préstamo de sobregiro con penalización conductual (RF-06, Sección 1.4).
/// </summary>
public sealed class OverdraftPrompt : Form
{
    private static bool _isOpen;

    private OverdraftPrompt(WalletState state, Action onConfirmOverdraft)
    {
        Text = "Autorregulador AO — Préstamo de Sobregiro (RF-06)";
        Size = new Size(440, 260);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        BackColor = Color.FromArgb(24, 24, 27);
        ForeColor = Color.FromArgb(244, 244, 245);

        double maxLoanMinutes = (state.MaxOverdraftSeconds / Math.Max(1.0, state.PenaltyFactorP)) / 60.0;
        double maxDebtMinutes = state.MaxOverdraftSeconds / 60.0;

        var lblHeader = new Label
        {
            Text = "¿Activar Modo Sobregiro de Emergencia?",
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = Color.FromArgb(251, 191, 36),
            Location = new Point(20, 18),
            AutoSize = true
        };

        var lblDetails = new Label
        {
            Text = $"Tu saldo de ocio está por agotarse ({FormatTime(state.BalanceSeconds)}).\n\n" +
                   $"• Factor de penalización (P): {state.PenaltyFactorP:F1}x\n" +
                   $"• Tiempo real de ocio prestado: hasta {maxLoanMinutes:F1} min\n" +
                   $"• Tope máximo de deuda (D_max): -{maxDebtMinutes:F0} min\n\n" +
                   "Todo el tiempo de estudio futuro (WHITE) se destinará primero a saldar la deuda hasta volver a 00:00.",
            Font = new Font("Segoe UI", 9.2F, FontStyle.Regular),
            Location = new Point(20, 50),
            Size = new Size(390, 115)
        };

        var btnAccept = new Button
        {
            Text = "Activar Sobregiro",
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            BackColor = Color.FromArgb(217, 119, 6),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Location = new Point(195, 175),
            Size = new Size(130, 34),
            Cursor = Cursors.Hand
        };
        btnAccept.FlatAppearance.BorderSize = 0;
        btnAccept.Click += (_, _) =>
        {
            onConfirmOverdraft();
            DialogResult = DialogResult.OK;
            Close();
        };

        var btnCancel = new Button
        {
            Text = "Cancelar",
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            BackColor = Color.FromArgb(63, 63, 70),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Location = new Point(335, 175),
            Size = new Size(75, 34),
            Cursor = Cursors.Hand
        };
        btnCancel.FlatAppearance.BorderSize = 0;
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.Add(lblHeader);
        Controls.Add(lblDetails);
        Controls.Add(btnAccept);
        Controls.Add(btnCancel);
    }

    public static void ShowPromptIfNotOpen(WalletState currentState, Action onConfirmOverdraft)
    {
        if (_isOpen) return;

        if (!currentState.IsOverdraftEnabledByTutor || currentState.IsOverdraftActiveByStudent)
        {
            return;
        }

        if (currentState.BalanceSeconds <= -currentState.MaxOverdraftSeconds)
        {
            return;
        }

        try
        {
            _isOpen = true;
            using var dialog = new OverdraftPrompt(currentState, onConfirmOverdraft);
            dialog.ShowDialog();
        }
        finally
        {
            _isOpen = false;
        }
    }

    private static string FormatTime(double seconds)
    {
        string sign = seconds < 0 ? "-" : "";
        TimeSpan ts = TimeSpan.FromSeconds(Math.Abs(seconds));
        return $"{sign}{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";
    }
}
