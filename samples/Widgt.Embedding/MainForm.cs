// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer

using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Web.WebView2.WinForms;
using Widgt.Client;
using Widgt.Contracts;

namespace Widgt.Embedding;

/// <summary>Lists the widgets on a Widgt server and shows the selected one in an embedded browser.</summary>
public partial class MainForm : Form
{
    private readonly Uri server;
    private readonly WidgtClient client;
    private readonly HubConnection hub;
    private readonly WebView2 webView;
    private readonly StringFormat renderFormat;

    public MainForm(Uri server, WidgtClient client)
    {
        this.server = server;
        this.client = client;

        InitializeComponent();

        SuspendLayout();
        webView = new WebView2 { Dock = DockStyle.Fill };
        splitContainer3.Panel1.Controls.Add(webView);
        ResumeLayout(true);

        Font = SystemFonts.DialogFont;
        renderFormat = new StringFormat(StringFormat.GenericDefault)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
        };

        listBoxWidgets.DrawMode = DrawMode.OwnerDrawVariable;
        listBoxWidgets.MeasureItem += (_, e) => e.ItemHeight = 48;
        listBoxWidgets.DrawItem += DrawWidget;
        listBoxWidgets.SelectedIndexChanged += (_, _) => ShowSelectedWidget();

        // Notifications arrive on a background thread, so marshal them onto the UI thread.
        hub = WidgtClient.CreateHubConnection(
            server,
            (id, slug) => BeginInvoke(() => OnWidgetsChanged($"[DEPLOYED] {id}")),
            (id, slug) => BeginInvoke(() => OnWidgetsChanged($"[REMOVED] {id}")));

        Load += async (_, _) => await StartAsync();
        FormClosed += async (_, _) => await hub.DisposeAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            await webView.EnsureCoreWebView2Async();
            webView.CoreWebView2.WebMessageReceived += (_, e) => Log(e.TryGetWebMessageAsString());
            webView.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess) Log($"Navigation failed: {e.WebErrorStatus}");
            };

            await hub.StartAsync();
            Log($"Connected to {server}");
            await ReloadWidgetsAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or WidgtApiException or InvalidOperationException)
        {
            Log($"Could not reach the Widgt server at {server}: {ex.Message}");
        }
    }

    private async void OnWidgetsChanged(string message)
    {
        Log(message);
        await ReloadWidgetsAsync();
    }

    private async Task ReloadWidgetsAsync()
    {
        var selected = (listBoxWidgets.SelectedItem as WidgetDto)?.Slug;
        var widgets = await client.GetWidgetsAsync();

        listBoxWidgets.BeginUpdate();
        listBoxWidgets.Items.Clear();
        foreach (var widget in widgets)
        {
            listBoxWidgets.Items.Add(widget);
            if (widget.Slug == selected) listBoxWidgets.SelectedItem = widget;
        }

        listBoxWidgets.EndUpdate();
    }

    private void ShowSelectedWidget()
    {
        if (listBoxWidgets.SelectedItem is not WidgetDto widget) return;

        propertyGrid.SelectedObject = widget;
        if (widget.StartFilePath is not null && webView.CoreWebView2 is not null)
        {
            webView.CoreWebView2.Navigate(new Uri(server, widget.StartFilePath).ToString());
        }
    }

    private void DrawWidget(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;

        var widget = (WidgetDto)listBoxWidgets.Items[e.Index];
        e.DrawBackground();
        using (var brush = new SolidBrush(e.ForeColor))
        {
            e.Graphics.DrawString($"{widget.Name ?? widget.Slug}\n{widget.Id}", e.Font ?? Font, brush, e.Bounds, renderFormat);
        }

        e.DrawFocusRectangle();
    }

    private void developerToolsToolStripMenuItem_Click(object sender, EventArgs e) => webView.CoreWebView2?.OpenDevToolsWindow();

    private void Log(string message) => richTextBoxLog.AppendText(message + Environment.NewLine);
}
