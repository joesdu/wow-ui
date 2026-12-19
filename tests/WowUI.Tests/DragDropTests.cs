using System.Runtime.InteropServices;
using System.Text;
using WowUI.AntDesign;
using WowUI.ArcDesign;
using WowUI.Browser;
using WowUI.Compiler.Core;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class DragDropTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder(int width, int height)
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Window.Width = width;
        builder.Window.Height = height;
        return builder;
    }

    [Fact]
    public void DragDropCoordinator_InternalDragLifecycle_ActivatesPastThresholdSuppressesClickAndPreventsChildLeaveFlicker()
    {
        using var app = CreateHeadlessBuilder(600, 400).Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);
        var arena = session.Arena;
        var root = session.Context.Root;

        var container = arena.CreateNode(ElementTag.Div, "Container");
        var source = arena.CreateNode(ElementTag.Div, "DragSource");
        var dropZone = arena.CreateNode(ElementTag.Div, "DropZone");
        var dropChildA = arena.CreateNode(ElementTag.Text, "DropChildA");
        var dropChildB = arena.CreateNode(ElementTag.Text, "DropChildB");
        arena.AppendChild(root, container);
        arena.AppendChild(container, source);
        arena.AppendChild(container, dropZone);
        arena.AppendChild(dropZone, dropChildA);
        arena.AppendChild(dropZone, dropChildB);

        StyleResolver.SetInlineStyle(arena, container, new StyleDeclaration { Width = 600f, Height = 400f, IsFlexRow = true, Gap = 20f });
        StyleResolver.SetInlineStyle(arena, source, new StyleDeclaration { Width = 120f, Height = 100f });
        StyleResolver.SetInlineStyle(arena, dropZone, new StyleDeclaration { Width = 300f, Height = 200f, IsFlexRow = true });
        StyleResolver.SetInlineStyle(arena, dropChildA, new StyleDeclaration { Width = 150f, Height = 200f });
        StyleResolver.SetInlineStyle(arena, dropChildB, new StyleDeclaration { Width = 150f, Height = 200f });
        arena.SetDraggable(source, true);

        var log = new List<string>();
        var clicks = 0;
        var zoneEnters = 0;
        var zoneLeaves = 0;
        string? droppedPayload = null;

        arena.AddEventListener(source, EventKind.Click, _ => clicks++);
        arena.AddEventListener(source, EventKind.DragStart, e =>
        {
            log.Add("DragStart");
            e.DataTransfer!.SetData("text/x-item", "card-42");
            e.DataTransfer.AllowedEffects = DragDropEffect.Move;
        });
        arena.AddEventListener(source, EventKind.DragEnd, e => log.Add($"DragEnd:{e.DataTransfer?.DropEffect}"));
        arena.AddEventListener(dropZone, EventKind.DragEnter, _ => zoneEnters++);
        arena.AddEventListener(dropZone, EventKind.DragLeave, _ => zoneLeaves++);
        arena.AddEventListener(dropZone, EventKind.DragOver, e =>
        {
            if (e.DataTransfer?.HasFormat("text/x-item") == true)
            {
                e.DataTransfer.DropEffect = DragDropEffect.Move;
                e.PreventDefault();
            }
        });
        arena.AddEventListener(dropZone, EventKind.Drop, e =>
        {
            droppedPayload = e.DataTransfer?.GetData("text/x-item");
            log.Add($"Drop:{droppedPayload}");
            e.DataTransfer!.DropEffect = DragDropEffect.Move;
            e.PreventDefault();
        });

        session.RenderFrame(16.0);

        // 1. Sub-threshold movement (< 5px) must NOT activate drag and MUST still click.
        window.SimulatePointerDown(40f, 40f);
        window.SimulatePointerMove(42f, 41f);
        Assert.False(session.Input.DragDrop.IsDragging);
        window.SimulatePointerUp(42f, 41f);
        Assert.Equal(1, clicks);
        Assert.Empty(log);

        // 2. Drag past threshold into dropChildA, then across into dropChildB (same dropZone parent):
        //    dropZone must receive exactly ONE DragEnter and ZERO flicker DragLeave events.
        window.SimulatePointerDown(40f, 40f);
        window.SimulatePointerMove(180f, 60f); // hits dropChildA inside dropZone
        Assert.True(session.Input.DragDrop.IsDragging);
        Assert.True((arena.GetState(source) & ElementStateFlags.Dragging) != 0);
        Assert.True((arena.GetState(dropZone) & ElementStateFlags.DragOver) != 0);
        Assert.Equal(1, zoneEnters);
        Assert.Equal(0, zoneLeaves);

        window.SimulatePointerMove(340f, 60f); // hits dropChildB inside SAME dropZone
        Assert.Equal(1, zoneEnters);
        Assert.Equal(0, zoneLeaves);
        Assert.True((arena.GetState(dropZone) & ElementStateFlags.DragOver) != 0);

        // 3. Release on dropChildB: Drop bubbles to dropZone, DragEnd fires on source, Click is suppressed.
        window.SimulatePointerUp(340f, 60f);
        Assert.False(session.Input.DragDrop.IsDragging);
        Assert.Equal("card-42", droppedPayload);
        Assert.Equal(1, clicks); // suppressed!
        Assert.Equal(ElementStateFlags.None, arena.GetState(source) & ElementStateFlags.Dragging);
        Assert.Equal(ElementStateFlags.None, arena.GetState(dropZone) & ElementStateFlags.DragOver);
        Assert.Equal(["DragStart", "Drop:card-42", "DragEnd:Move"], log);

        // 4. Escape cancels an active drag cleanly.
        log.Clear();
        window.SimulatePointerDown(40f, 40f);
        window.SimulatePointerMove(200f, 60f);
        Assert.True(session.Input.DragDrop.IsDragging);
        window.SimulateKeyDown(VirtualKey.Escape);
        Assert.False(session.Input.DragDrop.IsDragging);
        Assert.Equal(["DragStart", "DragEnd:None"], log);
        Assert.Equal(1, zoneLeaves);
    }

    [Fact]
    public void DragDropReorder_MoveItemAndInsertionIndex_WorkAcrossHorizontalAndVerticalBounds()
    {
        var src = new[] { "A", "B", "C", "D" };
        Assert.Equal(["B", "C", "A", "D"], DragDropReorder.MoveItem(src, 0, 2));
        Assert.Equal(["D", "A", "B", "C"], DragDropReorder.MoveItem(src, 3, 0));
        Assert.Equal(["A", "B", "C", "D"], DragDropReorder.MoveItem(src, 1, 1));

        var box = new LayoutRect(100f, 200f, 80f, 40f);
        Assert.Equal(1, DragDropReorder.ComputeInsertionIndex(box, 120f, 210f, horizontal: true, targetIndex: 1, itemCount: 4));
        Assert.Equal(2, DragDropReorder.ComputeInsertionIndex(box, 160f, 210f, horizontal: true, targetIndex: 1, itemCount: 4));
        Assert.Equal(1, DragDropReorder.ComputeInsertionIndex(box, 120f, 205f, horizontal: false, targetIndex: 1, itemCount: 4));
        Assert.Equal(2, DragDropReorder.ComputeInsertionIndex(box, 120f, 230f, horizontal: false, targetIndex: 1, itemCount: 4));
    }

    [Fact]
    public void DragDropCompilerAndStyle_SupportsDraggableEventsAndDragPseudoClasses()
    {
        const string source = """
            @namespace Demo.Dnd;
            @component DragCard(bool CanDrag = true) {
              return (
                <div class="card"
                     draggable={CanDrag}
                     state:drag-over={CanDrag}
                     onDragStart={OnStart}
                     onDragOver={OnOver}
                     onDrop={OnDrop}>
                  <text>Item</text>
                </div>
              );
            }
            <style scoped>
            .card {
              opacity: 1;
            }
            .card:dragging {
              opacity: 0.5;
            }
            .card:drag-over {
              border-width: 2px;
            }
            </style>
            """;

        var parsed = WowUiParser.Parse("DragCard.wowui", source);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == WowDiagnosticSeverity.Error);

        var emitted = WowUiCodeEmitter.EmitComponentCode(parsed);
        Assert.Contains("SetDraggable(", emitted, StringComparison.Ordinal);
        Assert.Contains("EventKind.DragStart", emitted, StringComparison.Ordinal);
        Assert.Contains("EventKind.DragOver", emitted, StringComparison.Ordinal);
        Assert.Contains("EventKind.Drop", emitted, StringComparison.Ordinal);
        Assert.Contains("ElementStateFlags.Dragging", emitted, StringComparison.Ordinal);
        Assert.Contains("ElementStateFlags.DragOver", emitted, StringComparison.Ordinal);

        Assert.True(StyleSelector.TryParse(".card:dragging", out var draggingSel, out _));
        Assert.NotNull(draggingSel);
        Assert.Equal(ElementStateFlags.Dragging, draggingSel!.Subject.RequiredState);
        Assert.True(StyleSelector.TryParse(".card:drag-over", out var dragOverSel, out _));
        Assert.NotNull(dragOverSel);
        Assert.Equal(ElementStateFlags.DragOver, dragOverSel!.Subject.RequiredState);
    }

    [Fact]
    public void PlatformProtocols_Win32MacOsWaylandX11AndUriList_DecodeAccurately()
    {
        // RFC 2483 text/uri-list (comments, CRLF, percent-encoded UTF-8, Windows drive URI, Unix URI)
        const string uriList = "# comment line\r\nfile:///home/user/My%20File%20%E6%B5%8B%E8%AF%95.png\r\nfile://localhost/C:/docs/report%201.csv\nhttps://ignored.example/x\n";
        var paths = UriListParser.ParseLocalFilePaths(uriList);
        Assert.Equal(2, paths.Count);
        Assert.Equal("/home/user/My File 测试.png", paths[0]);
        Assert.Equal("C:/docs/report 1.csv", paths[1]);

        // Win32 OLE IDropTarget ABI struct layouts & flag decoders
        Assert.Equal(8, Marshal.SizeOf<Win32PointL>());
        Assert.Equal(IntPtr.Size == 8 ? 32 : 20, Marshal.SizeOf<Win32FormatEtc>());
        Assert.Equal(IntPtr.Size == 8 ? 24 : 12, Marshal.SizeOf<Win32StgMedium>());
        Assert.Equal(DragDropEffect.Copy | DragDropEffect.Move, Win32DropTargetDecoder.ToDragDropEffect(Win32DropTargetDecoder.DropEffectCopy | Win32DropTargetDecoder.DropEffectMove));
        Assert.Equal(Win32DropTargetDecoder.DropEffectCopy, Win32DropTargetDecoder.FromDragDropEffect(DragDropEffect.Copy));
        Assert.Equal(
            KeyModifiers.Control | KeyModifiers.Shift,
            Win32DropTargetDecoder.DecodeModifiers(Win32DropTargetDecoder.MkControl | Win32DropTargetDecoder.MkShift));
        var (wlx, wly) = Win32DropTargetDecoder.ClientPixelsToLogical(300, 150, 1.5f);
        Assert.Equal(200f, wlx, 0.01f);
        Assert.Equal(100f, wly, 0.01f);

        // macOS Cocoa NSDraggingDestination mapper
        Assert.Equal(DragDropEffect.Copy | DragDropEffect.Link, MacOsDragDropMapper.ToDragDropEffect(MacOsDragDropMapper.DragOperationCopy | MacOsDragDropMapper.DragOperationLink));
        Assert.Equal(MacOsDragDropMapper.DragOperationMove, MacOsDragDropMapper.FromDragDropEffect(DragDropEffect.Move));
        var (mlx, mly) = MacOsDragDropMapper.CocoaDraggingLocationToLogical(new CGPoint(120.0, 100.0), contentHeight: 600.0);
        Assert.Equal(120f, mlx, 0.01f);
        Assert.Equal(500f, mly, 0.01f);

        // Linux Wayland wl_data_device & X11 XDND v5 protocol helpers
        Assert.Equal(6, LinuxDragDropProtocol.WlDataDeviceListenerSlotCount);
        Assert.Equal(3, LinuxDragDropProtocol.WlDataOfferListenerSlotCount);
        Assert.Equal(
            LinuxDragDropProtocol.MimeUriList,
            LinuxDragDropProtocol.SelectPreferredMimeType(["text/plain", "text/uri-list", "image/png"]));
        Assert.Equal(
            LinuxDragDropProtocol.MimeTextUtf8,
            LinuxDragDropProtocol.SelectPreferredMimeType(["text/plain", "text/plain;charset=utf-8"]));
        Assert.Equal(DragDropEffect.Copy | DragDropEffect.Move, LinuxDragDropProtocol.FromWaylandDndActions(LinuxDragDropProtocol.WlDndActionCopy | LinuxDragDropProtocol.WlDndActionMove));
        Assert.Equal(LinuxDragDropProtocol.WlDndActionCopy, LinuxDragDropProtocol.ToWaylandDndAction(DragDropEffect.Copy));

        var decodedFiles = LinuxDragDropProtocol.DecodePayload(LinuxDragDropProtocol.MimeUriList, Encoding.UTF8.GetBytes("file:///tmp/data.csv\r\n\0"), DragDropEffect.Copy);
        Assert.True(decodedFiles.HasFiles);
        Assert.Single(decodedFiles.Files);
        Assert.Equal("data.csv", decodedFiles.Files[0].Name);

        var packed = LinuxDragDropProtocol.PackXdndPosition(640, 480);
        var (ux, uy) = LinuxDragDropProtocol.UnpackXdndPosition(packed);
        Assert.Equal((640, 480), (ux, uy));
    }

    [Fact]
    public void DesktopHost_AntUploadDragger_ExternalFileDropFiltersAcceptUpdatesHoverAndAddsFiles()
    {
        using var app = CreateHeadlessBuilder(800, 500)
            .UseAntDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        var changedFiles = new List<string>();
        IReadOnlyList<DroppedFile>? droppedCallbackFiles = null;

        var dragger = new AntUploadDragger
        {
            Title = "Drop files here",
            Hint = "Supports PNG & PDF",
            Multiple = true,
            Accept = ".png,.pdf",
            OnChange = (file, _) => changedFiles.Add(file.Name),
            OnFilesDropped = files => droppedCallbackFiles = files
        };
        session.Mount(dragger);
        session.RenderFrame(16.0);

        var dragBox = session.Arena.GetBoxModel(dragger.RootNode).BorderBox;
        var dropX = dragBox.X + MathF.Min(dragBox.Width * 0.5f, 100f);
        var dropY = dragBox.Y + MathF.Min(dragBox.Height * 0.5f, 50f);

        var files = new[]
        {
            new DroppedFile("C:/tmp/diagram.png", "diagram.png", 4096, "image/png"),
            new DroppedFile("C:/tmp/ignored.txt", "ignored.txt", 128, "text/plain"),
            new DroppedFile("C:/tmp/spec.pdf", "spec.pdf", 8192, "application/pdf")
        };
        var transfer = DragDataTransfer.CreateExternalFiles(files, DragDropEffect.Copy);

        var enterEffect = window.SimulateExternalDragEnter(dropX, dropY, transfer);
        Assert.Equal(DragDropEffect.Copy, enterEffect);
        Assert.True(dragger.IsDragOver);

        var dropEffect = window.SimulateExternalDrop(dropX, dropY, transfer);
        Assert.Equal(DragDropEffect.Copy, dropEffect);
        Assert.False(dragger.IsDragOver);
        Assert.NotNull(droppedCallbackFiles);
        Assert.Equal(2, droppedCallbackFiles!.Count);
        Assert.Equal(["diagram.png", "spec.pdf"], changedFiles);
        Assert.Equal(2, dragger.UploadRef!.FileList.Count);

        // Disabled dragger must reject drops.
        dragger.Disabled = true;
        var disabledEffect = window.SimulateExternalDragOver(dropX, dropY, transfer);
        Assert.Equal(DragDropEffect.None, disabledEffect);
        Assert.False(dragger.IsDragOver);
    }

    [Fact]
    public void DesktopHost_ArcDockLayout_PointerDragReordersTabsAndTransfersPaneAcrossGroups()
    {
        using var app = CreateHeadlessBuilder(960, 540)
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        var layoutChanges = 0;
        var dock = new ArcDockLayout
        {
            Groups =
            [
                new ArcDockGroupModel("left", [
                    new ArcDockPaneModel("p1", "Program.cs"),
                    new ArcDockPaneModel("p2", "MainView.wowui"),
                    new ArcDockPaneModel("p3", "Styles.less")
                ], ActivePaneId: "p1"),
                new ArcDockGroupModel("right", [
                    new ArcDockPaneModel("p4", "Output")
                ], ActivePaneId: "p4")
            ],
            ActiveGroupId = "left",
            OnLayoutChanged = _ => layoutChanges++
        };
        session.Mount(dock);
        session.RenderFrame(16.0);

        var tabNodes = CollectNodesByClass(session.Arena, dock.RootNode, "arc-dock-tab");
        Assert.Equal(4, tabNodes.Count);

        var tab1Box = session.Arena.GetBoxModel(tabNodes[0]).BorderBox;
        var tab3Box = session.Arena.GetBoxModel(tabNodes[2]).BorderBox;

        // 1. Drag tab 0 (p1) onto the right half of tab 2 (p3) to reorder p1 after p3.
        window.SimulatePointerDown(tab1Box.X + tab1Box.Width * 0.5f, tab1Box.Y + tab1Box.Height * 0.5f);
        window.SimulatePointerMove(tab3Box.X + tab3Box.Width * 0.8f, tab3Box.Y + tab3Box.Height * 0.5f);
        Assert.True(session.Input.DragDrop.IsDragging);
        window.SimulatePointerUp(tab3Box.X + tab3Box.Width * 0.8f, tab3Box.Y + tab3Box.Height * 0.5f);
        session.RenderFrame(16.0);

        Assert.True(layoutChanges >= 1);
        Assert.Equal(["p2", "p3", "p1"], dock.Groups![0].Panes!.Select(p => p.PaneId).ToArray());

        // 2. Drag the first tab in left group (now p2) onto the right group body to transfer across groups.
        var groupNodes = CollectNodesByClass(session.Arena, dock.RootNode, "arc-dock-group");
        var refreshedTabs = CollectNodesByClass(session.Arena, dock.RootNode, "arc-dock-tab");
        Assert.Equal(2, groupNodes.Count);
        var leftFirstTabBox = session.Arena.GetBoxModel(refreshedTabs[0]).BorderBox;
        var rightGroupBox = session.Arena.GetBoxModel(groupNodes[1]).BorderBox;

        window.SimulatePointerDown(leftFirstTabBox.X + leftFirstTabBox.Width * 0.5f, leftFirstTabBox.Y + leftFirstTabBox.Height * 0.5f);
        window.SimulatePointerMove(rightGroupBox.X + rightGroupBox.Width * 0.5f, rightGroupBox.Y + rightGroupBox.Height * 0.7f);
        window.SimulatePointerUp(rightGroupBox.X + rightGroupBox.Width * 0.5f, rightGroupBox.Y + rightGroupBox.Height * 0.7f);
        session.RenderFrame(16.0);

        Assert.Equal(["p3", "p1"], dock.Groups![0].Panes!.Select(p => p.PaneId).ToArray());
        Assert.Equal(["p4", "p2"], dock.Groups![1].Panes!.Select(p => p.PaneId).ToArray());
        Assert.Equal("right", dock.ActiveGroupId);
        Assert.Equal("p2", dock.Groups![1].ActivePaneId);
    }

    [Fact]
    public void DesktopHost_ArcWorkflowCanvas_ExternalFileAndPaletteDropsProjectWorldCoordsWithUndo()
    {
        using var app = CreateHeadlessBuilder(800, 500)
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        var externalDropCalls = 0;
        var canvas = new ArcWorkflowCanvas
        {
            WidthPx = 720f,
            HeightPx = 440f,
            PanX = 40f,
            PanY = 20f,
            Zoom = 2.0f,
            Nodes = [new ArcWorkflowNode("n1", "Start", 10f, 10f)],
            OnExternalDrop = (_, _, _) => externalDropCalls++
        };
        session.Mount(canvas);
        session.RenderFrame(16.0);

        var vpBox = session.Arena.GetBoxModel(canvas.ViewportNode).BorderBox;
        var dropScreenX = vpBox.X + 240f; // localX = 240 -> worldX = (240 - 40) / 2 = 100
        var dropScreenY = vpBox.Y + 120f; // localY = 120 -> worldY = (120 - 20) / 2 = 50

        var fileTransfer = DragDataTransfer.CreateExternalFiles([new DroppedFile("C:/flows/pipeline.json", "pipeline.json", 512)], DragDropEffect.Copy);
        Assert.Equal(DragDropEffect.Copy, window.SimulateExternalDragEnter(dropScreenX, dropScreenY, fileTransfer));
        Assert.True(canvas.IsDragOver);

        Assert.Equal(DragDropEffect.Copy, window.SimulateExternalDrop(dropScreenX, dropScreenY, fileTransfer));
        Assert.False(canvas.IsDragOver);
        Assert.Equal(1, externalDropCalls);
        Assert.Equal(2, canvas.CurrentNodes.Count);
        var created = canvas.CurrentNodes[1];
        Assert.Equal("pipeline.json", created.Title);
        Assert.Equal(100f, created.X, 0.01f);
        Assert.Equal(50f, created.Y, 0.01f);
        Assert.Equal(created.Id, canvas.SelectedNodeId);
        Assert.True(canvas.CanUndo);

        // Undo removes dropped node, Redo restores it.
        Assert.True(canvas.Undo());
        Assert.Single(canvas.CurrentNodes);
        Assert.True(canvas.Redo());
        Assert.Equal(2, canvas.CurrentNodes.Count);

        // Also verify in-app palette node drop using LocalPayload = ArcWorkflowNode.
        var palettePayload = DragDataTransfer.CreateInternal(
            sourceNode: session.Context.Root,
            format: ArcWorkflowCanvas.WorkflowNodeDragFormat,
            data: "HTTP Request",
            localPayload: new ArcWorkflowNode("tpl-http", "HTTP Request", 0f, 0f, Kind: ArcWorkflowNodeKind.Action, Badge: "GET"),
            allowedEffects: DragDropEffect.Copy);
        var dropEvt = new RoutedEvent(EventKind.Drop, canvas.ViewportNode)
        {
            PointerX = vpBox.X + 340f, // localX = 340 -> worldX = (340 - 40) / 2 = 150
            PointerY = vpBox.Y + 220f, // localY = 220 -> worldY = (220 - 20) / 2 = 100
            DataTransfer = palettePayload
        };
        _ = session.Arena.DispatchEvent(dropEvt);
        Assert.Equal(3, canvas.CurrentNodes.Count);
        Assert.Equal("HTTP Request", canvas.CurrentNodes[2].Title);
        Assert.Equal(150f, canvas.CurrentNodes[2].X, 0.01f);
        Assert.Equal(100f, canvas.CurrentNodes[2].Y, 0.01f);
    }

    [Fact]
    public void DesktopHost_ArcDataGrid_ColumnRowDragReorderAndCsvExternalDropImport()
    {
        using var app = CreateHeadlessBuilder(900, 540)
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();
        var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

        var colReorderCount = 0;
        var rowReorderCount = 0;
        IReadOnlyList<DroppedFile>? droppedFiles = null;

        var grid = new ArcDataGrid
        {
            Columns =
            [
                new ArcDataGridColumn("name", "Name", 140f),
                new ArcDataGridColumn("role", "Role", 140f),
                new ArcDataGridColumn("score", "Score", 100f, Numeric: true)
            ],
            Rows =
            [
                new ArcDataGridRow("r1", new Dictionary<string, string> { ["name"] = "Alice", ["role"] = "Eng", ["score"] = "95" }),
                new ArcDataGridRow("r2", new Dictionary<string, string> { ["name"] = "Bob", ["role"] = "PM", ["score"] = "88" }),
                new ArcDataGridRow("r3", new Dictionary<string, string> { ["name"] = "Cara", ["role"] = "Des", ["score"] = "92" })
            ],
            OnColumnsReordered = _ => colReorderCount++,
            OnRowsReordered = _ => rowReorderCount++,
            OnFilesDropped = files => droppedFiles = files
        };
        session.Mount(grid);
        session.RenderFrame(16.0);

        // 1. Drag column header 0 ("Name") onto column header 2 ("Score")
        var headers = CollectNodesByClass(session.Arena, grid.RootNode, "arc-datagrid-th");
        Assert.Equal(3, headers.Count);
        var h0 = session.Arena.GetBoxModel(headers[0]).BorderBox;
        var h2 = session.Arena.GetBoxModel(headers[2]).BorderBox;

        window.SimulatePointerDown(h0.X + h0.Width * 0.5f, h0.Y + h0.Height * 0.5f);
        window.SimulatePointerMove(h2.X + h2.Width * 0.5f, h2.Y + h2.Height * 0.5f);
        window.SimulatePointerUp(h2.X + h2.Width * 0.5f, h2.Y + h2.Height * 0.5f);
        session.RenderFrame(16.0);

        Assert.Equal(1, colReorderCount);
        Assert.Equal(["role", "score", "name"], grid.Columns!.Select(c => c.Key).ToArray());

        // 2. Drag row handle 2 ("Cara") onto row 0 ("Alice")
        var handles = CollectNodesByClass(session.Arena, grid.RootNode, "arc-datagrid-rownum-cell");
        Assert.Equal(3, handles.Count);
        var r2Box = session.Arena.GetBoxModel(handles[2]).BorderBox;
        var r0Box = session.Arena.GetBoxModel(handles[0]).BorderBox;

        window.SimulatePointerDown(r2Box.X + r2Box.Width * 0.5f, r2Box.Y + r2Box.Height * 0.5f);
        window.SimulatePointerMove(r0Box.X + r0Box.Width * 0.5f, r0Box.Y + r0Box.Height * 0.5f);
        window.SimulatePointerUp(r0Box.X + r0Box.Width * 0.5f, r0Box.Y + r0Box.Height * 0.5f);
        session.RenderFrame(16.0);

        Assert.Equal(1, rowReorderCount);
        Assert.Equal(["r3", "r1", "r2"], grid.Rows!.Select(r => r.Id).ToArray());

        // 3. External CSV file drop imports rows respecting current columns
        var csvBytes = Encoding.UTF8.GetBytes("Role,Score,Name\r\nLead,99,\"Dana, Jr.\"\r\nQA,91,Evan\r\n");
        var csvFile = new DroppedFile("C:/imports/team.csv", "team.csv", csvBytes.Length, "text/csv", csvBytes);
        var gridBox = session.Arena.GetBoxModel(grid.RootNode).BorderBox;
        var dropEffect = window.SimulateExternalDrop(
            gridBox.X + gridBox.Width * 0.5f,
            gridBox.Y + gridBox.Height * 0.5f,
            DragDataTransfer.CreateExternalFiles([csvFile], DragDropEffect.Copy));

        Assert.Equal(DragDropEffect.Copy, dropEffect);
        Assert.NotNull(droppedFiles);
        Assert.Equal(2, grid.VisibleRowCount);
        Assert.Equal("Lead", grid.GetCellValue(0, 0));
        Assert.Equal("99", grid.GetCellValue(0, 1));
        Assert.Equal("Dana, Jr.", grid.GetCellValue(0, 2));
        Assert.Equal("Evan", grid.GetCellValue(1, 2));
    }

    [Fact]
    public void BrowserHost_ExternalDropJson_RoutesIntoAntUploadDraggerAndRequestsRender()
    {
        var app = WowUIBrowserApplication.CreateBuilder()
            .UseAntDesign()
            .ConfigureBrowser(o => { o.Width = 800f; o.Height = 500f; })
            .Build();
        using var session = app.CreateSession();

        var dragger = new AntUploadDragger { Title = "Browser Drop Zone", Multiple = true };
        session.Mount(dragger);
        session.RenderFrame(16.0);

        var renderRequests = 0;
        session.RenderRequested += () => renderRequests++;

        var box = session.Arena.GetBoxModel(dragger.RootNode).BorderBox;
        var x = box.X + MathF.Min(box.Width * 0.5f, 100f);
        var y = box.Y + MathF.Min(box.Height * 0.5f, 40f);

        const string filesJson = """[{"name":"browser-shot.png","sizeBytes":2048,"contentType":"image/png","path":"browser-shot.png"}]""";
        var enterEffect = session.Platform.Events.HandleExternalDragDropJson(ExternalDragPhase.Enter, x, y, KeyModifiers.None, filesJson);
        Assert.Equal(DragDropEffect.Copy, enterEffect);
        Assert.True(dragger.IsDragOver);

        var dropEffect = session.Platform.Events.HandleExternalDragDropJson(ExternalDragPhase.Drop, x, y, KeyModifiers.None, filesJson);
        Assert.Equal(DragDropEffect.Copy, dropEffect);
        Assert.False(dragger.IsDragOver);
        Assert.Single(dragger.UploadRef!.FileList);
        Assert.Equal("browser-shot.png", dragger.UploadRef.FileList[0].Name);
        Assert.True(renderRequests >= 2);
    }

    private static List<NodeId> CollectNodesByClass(NodeArena arena, NodeId root, string className)
    {
        var atom = CssAtomRegistry.Intern(className);
        var results = new List<NodeId>();
        Visit(arena, root, atom, results);
        return results;
    }

    private static void Visit(NodeArena arena, NodeId node, ushort atom, List<NodeId> results)
    {
        if (node.IsNone || !arena.IsAlive(node)) return;
        foreach (var a in arena.GetClassAtoms(node))
        {
            if (a == atom)
            {
                results.Add(node);
                break;
            }
        }
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            Visit(arena, child, atom, results);
            child = arena.GetTopology(child).NextSibling;
        }
    }
}
