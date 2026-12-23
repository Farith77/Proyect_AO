using System;
using System.Drawing;
using System.Windows.Forms;

namespace AO.Agent.Interaction;

/// <summary>
/// Ventana que muestra el código temporal de vinculación (Device Code Flow inverso)
/// hasta que el Tutor lo apruebe desde el dashboard web (PC o celular).
/// </summary>
public sealed class DevicePairingWindow : Form
{
    private readonly Label _lblCode;
    private readonly Label _lblStatus;

    public DevicePairingWindow(string initialCode)
    {
        Text = "Autorregulador de Ocio — Vincular esta PC";
        Size = new Size(460, 290);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        BackColor = Color.FromArgb(248, 250, 252);
        ForeColor = Color.FromArgb(15, 23, 42);

        var lblTitle = new Label
        {
            Text = "Vincula esta computadora",
            Font = new Font("Segoe UI", 14F, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(24, 20),
            AutoSize = true
        };

        var lblInstructions = new Label
        {
            Text = "Abre el panel del Tutor en tu celular o PC, pulsa \"Vincular PC\" e ingresa este código:",
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            ForeColor = Color.FromArgb(71, 85, 105),
            Location = new Point(24, 54),
            Size = new Size(400, 40)
        };

        var codePanel = new Panel
        {
            Location = new Point(24, 102),
            Size = new Size(400, 74),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };

        _lblCode = new Label
        {
            Text = string.IsNullOrWhiteSpace(initialCode) ? "------" : initialCode,
            Font = new Font("Consolas", 28F, FontStyle.Bold),
            ForeColor = Color.FromArgb(5, 150, 105),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };
        codePanel.Controls.Add(_lblCode);

        _lblStatus = new Label
        {
            Text = "Esperando aprobación del Tutor...",
            Font = new Font("Segoe UI", 9.5F, FontStyle.Italic),
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(24, 188),
            Size = new Size(400, 24)
        };

        var btnHide = new Button
        {
            Text = "Ocultar en bandeja",
            Font = new Font("Segoe UI", 9F, FontStyle.Regular),
            BackColor = Color.FromArgb(226, 232, 240),
            ForeColor = Color.FromArgb(30, 41, 59),
            FlatStyle = FlatStyle.Flat,
            Location = new Point(274, 214),
            Size = new Size(150, 30),
            Cursor = Cursors.Hand
        };
        btnHide.FlatAppearance.BorderSize = 0;
        btnHide.Click += (_, _) => Hide();

        Controls.Add(lblTitle);
        Controls.Add(lblInstructions);
        Controls.Add(codePanel);
        Controls.Add(_lblStatus);
        Controls.Add(btnHide);
    }

    public void UpdatePairingCode(string code)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdatePairingCode(code));
            return;
        }
        _lblCode.Text = code;
    }

    public void UpdateStatus(string statusText)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => UpdateStatus(statusText));
            return;
        }
        _lblStatus.Text = statusText;
    }

    public void MarkApprovedAndClose(string studentProfile)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => MarkApprovedAndClose(studentProfile));
            return;
        }
        _lblStatus.ForeColor = Color.FromArgb(5, 150, 105);
        _lblStatus.Text = $"¡Vinculado a {studentProfile}! Iniciando...";
        Close();
    }
}
