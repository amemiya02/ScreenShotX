import AppKit
import ScreenShotXCore
import SwiftUI

/// The annotation toolbar: a row of tool and action buttons, and below it the
/// properties of the selected tool (spec 02, 2.6).
///
/// The bars are drawn by SwiftUI on a floating glass surface. Input is handled
/// here rather than by SwiftUI buttons: the toolbar lives in non-activating
/// panels of an app that is usually not active, where hover and clicks must
/// work all the same. The capture screen and pins share this implementation.
final class AnnotationToolbar {
    enum Action: Equatable {
        case tool(AnnotationTool)
        case undo, redo, cancel, done
        case output(CaptureRequest.Output)
        case color(PixelColor)
        case size(Int)
        /// Part of a bar that only swallows clicks.
        case none
    }

    struct Item {
        let symbol: String
        let action: Action
        let help: String
        /// The button that finishes the work; drawn in the accent colour.
        var prominent = false
        static let separator = Item(symbol: "", action: .none, help: "")
        var isSeparator: Bool { symbol.isEmpty }
    }

    private static let tools: [Item] = [
        Item(symbol: "rectangle", action: .tool(.rectangle), help: "Rectangle"),
        Item(symbol: "circle", action: .tool(.ellipse), help: "Ellipse"),
        Item(symbol: "arrow.up.right", action: .tool(.arrow), help: "Arrow"),
        Item(symbol: "line.diagonal", action: .tool(.line), help: "Line"),
        Item(symbol: "pencil.tip", action: .tool(.pencil), help: "Pencil (B)"),
        Item(symbol: "highlighter", action: .tool(.marker), help: "Marker"),
        Item(symbol: "checkerboard.rectangle", action: .tool(.mosaic), help: "Mosaic"),
        Item(symbol: "drop.halffull", action: .tool(.blur), help: "Blur"),
        Item(symbol: "textformat", action: .tool(.text), help: "Text (T)"),
        Item(symbol: "1.circle", action: .tool(.number), help: "Step number"),
        Item(symbol: "eraser", action: .tool(.eraser), help: "Eraser (E)"),
        .separator,
        Item(symbol: "arrow.uturn.backward", action: .undo, help: "Undo (⌘Z)"),
        Item(symbol: "arrow.uturn.forward", action: .redo, help: "Redo (⇧⌘Z)"),
        .separator,
    ]

    static let captureItems: [Item] =
        tools + [
            Item(symbol: "xmark", action: .cancel, help: "Cancel (Esc)"),
            Item(symbol: "text.viewfinder", action: .output(.ocr), help: "Copy recognized text"),
            Item(symbol: "pin", action: .output(.pin), help: "Pin to screen (⌘T)"),
            Item(symbol: "square.and.arrow.down", action: .output(.fileDialog), help: "Save (⌘S) · ⇧ click: quick save"),
            Item(symbol: "doc.on.doc", action: .output(.clipboard), help: "Copy (↩)", prominent: true),
        ]

    static let pinItems: [Item] =
        tools + [
            Item(symbol: "square.and.arrow.down", action: .output(.fileDialog), help: "Save (⌘S)"),
            Item(symbol: "doc.on.doc", action: .output(.clipboard), help: "Copy (⌘C)"),
            Item(symbol: "checkmark", action: .done, help: "Done (Esc)", prominent: true),
        ]

    let layout: ToolbarLayout
    let view: ToolbarHostingView
    private let state: ToolbarState
    /// A button was clicked, with the modifier keys held at the time.
    var onAction: ((Action, NSEvent.ModifierFlags) -> Void)?

    init(items: [Item]) {
        layout = ToolbarLayout(items: items)
        state = ToolbarState()
        view = ToolbarHostingView(rootView: ToolbarContent(state: state, layout: layout))
        view.layout = layout
        view.state = state
        view.frame = CGRect(origin: .zero, size: layout.size)
        view.onAction = { [weak self] action, flags in self?.onAction?(action, flags) }
    }

    /// The space the two bars need, without the room kept for the tooltip.
    var barsSize: CGSize { CGSize(width: layout.size.width, height: layout.barsHeight) }

    /// Takes the tool, its style and the undo state from the editor.
    func update(from editor: AnnotationEditor) {
        state.set(tool: editor.tool, style: editor.currentStyle,
                  canUndo: editor.document.canUndo, canRedo: editor.document.canRedo)
    }

    /// Places the bars with their top-left corner at `origin`, in the
    /// coordinates of a flipped superview. The tooltip goes above the bars
    /// when there is no room for it below them inside `limits`.
    func place(barsAt origin: CGPoint, limits: CGRect) {
        let frame = CGRect(
            x: origin.x, y: origin.y - ToolbarLayout.tipRoom, width: layout.size.width, height: layout.size.height)
        if view.frame != frame { view.frame = frame }
        state.setTooltipAbove(origin.y + layout.barsHeight + ToolbarLayout.tipRoom > limits.maxY)
    }

    /// Whether a point of the superview falls on one of the bars.
    func contains(_ point: CGPoint) -> Bool {
        !view.isHidden && view.superview != nil && view.interactiveItem(atSuperviewPoint: point) != nil
    }
}

// MARK: Geometry

/// Where everything of the toolbar sits, in top-down points from the top-left
/// corner of the hosting view. Drawing and hit-testing both read from here.
struct ToolbarLayout {
    static let barHeight: CGFloat = 42
    static let button: CGFloat = 32
    static let separator: CGFloat = 13
    static let inset: CGFloat = 5
    static let gap: CGFloat = 6
    static let paletteHeight: CGFloat = 36
    /// Room above and below the bars for the tooltip.
    static let tipRoom: CGFloat = 30
    static let stepButton: CGFloat = 28
    static let valueWidth: CGFloat = 76
    static let swatchSlot: CGFloat = 24

    let items: [AnnotationToolbar.Item]
    let itemRects: [CGRect]
    let bar: CGRect
    let size: CGSize
    var barsHeight: CGFloat { Self.barHeight + Self.gap + Self.paletteHeight }

    init(items: [AnnotationToolbar.Item]) {
        self.items = items
        var x = Self.inset
        var rects: [CGRect] = []
        let top = Self.tipRoom + (Self.barHeight - Self.button) / 2
        for item in items {
            let width = item.isSeparator ? Self.separator : Self.button
            rects.append(CGRect(x: x, y: top, width: width, height: Self.button))
            x += width
        }
        itemRects = rects
        let barWidth = x + Self.inset
        bar = CGRect(x: 0, y: Self.tipRoom, width: barWidth, height: Self.barHeight)
        let width = max(barWidth, Self.paletteWidth(colors: AnnotationPalette.colors.count))
        size = CGSize(width: width, height: Self.tipRoom * 2 + Self.barHeight + Self.gap + Self.paletteHeight)
    }

    static func paletteWidth(colors: Int) -> CGFloat {
        let size = 6 + stepButton + valueWidth + stepButton
        let swatches = colors == 0 ? 0 : separator + CGFloat(colors) * swatchSlot
        return size + swatches + 8
    }

    func palette(colors: Int) -> CGRect {
        CGRect(x: 0, y: bar.maxY + Self.gap, width: Self.paletteWidth(colors: colors), height: Self.paletteHeight)
    }

    func minusRect(in palette: CGRect) -> CGRect {
        CGRect(x: palette.minX + 6, y: palette.midY - Self.stepButton / 2, width: Self.stepButton, height: Self.stepButton)
    }

    func valueRect(in palette: CGRect) -> CGRect {
        CGRect(x: minusRect(in: palette).maxX, y: palette.minY, width: Self.valueWidth, height: palette.height)
    }

    func plusRect(in palette: CGRect) -> CGRect {
        minusRect(in: palette).offsetBy(dx: Self.stepButton + Self.valueWidth, dy: 0)
    }

    func dividerX(in palette: CGRect) -> CGFloat { plusRect(in: palette).maxX + Self.separator / 2 }

    func swatchRect(_ index: Int, in palette: CGRect) -> CGRect {
        let x = plusRect(in: palette).maxX + Self.separator + CGFloat(index) * Self.swatchSlot
        return CGRect(x: x, y: palette.midY - Self.swatchSlot / 2, width: Self.swatchSlot, height: Self.swatchSlot)
    }
}

/// What the toolbar shows. Changed only when a value really changes, so the
/// SwiftUI view is not rebuilt for every pointer move on the capture screen.
final class ToolbarState: ObservableObject {
    @Published private(set) var tool: AnnotationTool?
    @Published private(set) var style = AnnotationStyle()
    @Published private(set) var canUndo = false
    @Published private(set) var canRedo = false
    /// The element under the pointer, as an index into the hit list below.
    @Published var hovered: ToolbarHit?
    @Published var pressed: ToolbarHit?
    @Published private(set) var tooltip: ToolbarHit?
    @Published private(set) var tooltipAbove = false
    private var tooltipWork: DispatchWorkItem?

    func set(tool: AnnotationTool?, style: AnnotationStyle, canUndo: Bool, canRedo: Bool) {
        if self.tool != tool { self.tool = tool }
        if self.style != style { self.style = style }
        if self.canUndo != canUndo { self.canUndo = canUndo }
        if self.canRedo != canRedo { self.canRedo = canRedo }
    }

    func setTooltipAbove(_ above: Bool) {
        if tooltipAbove != above { tooltipAbove = above }
    }

    /// The tooltip appears after a short rest on a button.
    func hover(_ hit: ToolbarHit?) {
        guard hit != hovered else { return }
        hovered = hit
        tooltipWork?.cancel()
        tooltip = nil
        guard let hit, case .item = hit.kind else { return }
        let work = DispatchWorkItem { [weak self] in self?.tooltip = hit }
        tooltipWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: work)
    }

    func isEnabled(_ action: AnnotationToolbar.Action) -> Bool {
        switch action {
        case .undo: return canUndo
        case .redo: return canRedo
        default: return true
        }
    }
}

struct ToolbarHit: Equatable {
    enum Kind: Equatable {
        case item(Int)
        case minus, plus
        case swatch(Int)
        /// Bar background: swallows the click.
        case surface
    }
    let kind: Kind
}

// MARK: Input

/// Hosts the SwiftUI drawing and takes the mouse itself.
final class ToolbarHostingView: NSHostingView<ToolbarContent> {
    var layout: ToolbarLayout!
    var state: ToolbarState!
    var onAction: ((AnnotationToolbar.Action, NSEvent.ModifierFlags) -> Void)?

    required init(rootView: ToolbarContent) {
        super.init(rootView: rootView)
        sizingOptions = []
        addTrackingArea(
            NSTrackingArea(
                rect: .zero, options: [.activeAlways, .mouseMoved, .mouseEnteredAndExited, .inVisibleRect],
                owner: self, userInfo: nil))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    /// Converts to the layout's top-down coordinates.
    private func layoutPoint(_ local: CGPoint) -> CGPoint {
        isFlipped ? local : CGPoint(x: local.x, y: bounds.height - local.y)
    }

    func interactiveItem(atSuperviewPoint point: CGPoint) -> ToolbarHit? {
        guard let superview else { return nil }
        return hit(at: layoutPoint(convert(point, from: superview)))
    }

    private func hit(at point: CGPoint) -> ToolbarHit? {
        for (index, rect) in layout.itemRects.enumerated() where rect.contains(point) {
            let item = layout.items[index]
            if item.isSeparator || !state.isEnabled(item.action) { return ToolbarHit(kind: .surface) }
            return ToolbarHit(kind: .item(index))
        }
        if layout.bar.contains(point) { return ToolbarHit(kind: .surface) }
        guard let tool = state.tool else { return nil }
        let colors = tool.usesColor ? AnnotationPalette.colors.count : 0
        let palette = layout.palette(colors: colors)
        guard palette.contains(point) else { return nil }
        if layout.minusRect(in: palette).contains(point) { return ToolbarHit(kind: .minus) }
        if layout.plusRect(in: palette).contains(point) { return ToolbarHit(kind: .plus) }
        for index in 0..<colors where layout.swatchRect(index, in: palette).contains(point) {
            return ToolbarHit(kind: .swatch(index))
        }
        return ToolbarHit(kind: .surface)
    }

    private func hit(for event: NSEvent) -> ToolbarHit? {
        hit(at: layoutPoint(convert(event.locationInWindow, from: nil)))
    }

    override func hitTest(_ point: NSPoint) -> NSView? {
        guard !isHidden, interactiveItem(atSuperviewPoint: point) != nil else { return nil }
        return self
    }

    override func mouseMoved(with event: NSEvent) {
        state.hover(hit(for: event))
        super.mouseMoved(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        state.hover(nil)
    }

    override func mouseDown(with event: NSEvent) {
        guard let hit = hit(for: event) else { return }
        state.pressed = hit
        let action: AnnotationToolbar.Action
        switch hit.kind {
        case .item(let index): action = layout.items[index].action
        case .minus: action = .size(-1)
        case .plus: action = .size(1)
        case .swatch(let index): action = .color(AnnotationPalette.colors[index])
        case .surface: return
        }
        onAction?(action, event.modifierFlags)
    }

    override func mouseUp(with event: NSEvent) {
        state.pressed = nil
    }

    override func mouseDragged(with event: NSEvent) {}

    // A right click and the wheel mean the same over the toolbar as anywhere
    // else on the capture screen.
    override func rightMouseDown(with event: NSEvent) {
        superview?.rightMouseDown(with: event)
    }

    override func scrollWheel(with event: NSEvent) {
        superview?.scrollWheel(with: event)
    }
}

// MARK: Drawing

struct ToolbarContent: View {
    @ObservedObject var state: ToolbarState
    @ObservedObject private var localization = Localization.shared
    let layout: ToolbarLayout

    private var paletteColors: [PixelColor] {
        guard let tool = state.tool, tool.usesColor else { return [] }
        return AnnotationPalette.colors
    }

    var body: some View {
        ZStack(alignment: .topLeading) {
            Color.clear.frame(width: layout.size.width, height: layout.size.height)
            surfaces
            ForEach(Array(layout.items.enumerated()), id: \.offset) { index, item in
                itemView(item, index: index).placed(in: layout.itemRects[index])
            }
            if state.tool != nil { paletteContent }
            tooltip
        }
        .frame(width: layout.size.width, height: layout.size.height, alignment: .topLeading)
        .animation(.snappy(duration: 0.18), value: state.tool)
        .animation(.easeOut(duration: 0.12), value: state.hovered)
    }

    @ViewBuilder
    private var surfaces: some View {
        Color.clear
            .floatingSurface(in: Capsule(), withinWindow: true)
            .placed(in: layout.bar)
        if state.tool != nil {
            Color.clear
                .floatingSurface(in: Capsule(), withinWindow: true)
                .placed(in: layout.palette(colors: paletteColors.count))
                .transition(.opacity.combined(with: .scale(scale: 0.96, anchor: .top)))
        }
    }

    @ViewBuilder
    private func itemView(_ item: AnnotationToolbar.Item, index: Int) -> some View {
        if item.isSeparator {
            Capsule()
                .fill(Color.primary.opacity(0.16))
                .frame(width: 1, height: 18)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            let selected: Bool = {
                if case .tool(let tool) = item.action { return state.tool == tool }
                return false
            }()
            let enabled = state.isEnabled(item.action)
            let hovered = enabled && state.hovered == ToolbarHit(kind: .item(index))
            let pressed = state.pressed == ToolbarHit(kind: .item(index))
            ZStack {
                if selected {
                    Circle().fill(Color.accentColor.gradient)
                        .shadow(color: Color.accentColor.opacity(0.35), radius: 4, y: 1)
                } else if hovered {
                    Circle().fill(Color.primary.opacity(pressed ? 0.18 : 0.10))
                }
                Image(systemName: item.symbol)
                    .font(.system(size: 14.5, weight: item.prominent || selected ? .semibold : .regular))
                    .foregroundStyle(
                        selected ? AnyShapeStyle(.white)
                            : item.prominent ? AnyShapeStyle(Color.accentColor) : AnyShapeStyle(.primary))
                    .opacity(enabled ? 1 : 0.3)
            }
            .scaleEffect(pressed ? 0.92 : 1)
        }
    }

    @ViewBuilder
    private var paletteContent: some View {
        let palette = layout.palette(colors: paletteColors.count)
        stepButton("minus", hit: .minus).placed(in: layout.minusRect(in: palette))
        valueLabel.placed(in: layout.valueRect(in: palette))
        stepButton("plus", hit: .plus).placed(in: layout.plusRect(in: palette))
        if !paletteColors.isEmpty {
            Capsule()
                .fill(Color.primary.opacity(0.16))
                .frame(width: 1, height: 16)
                .position(x: layout.dividerX(in: palette), y: palette.midY)
            ForEach(Array(paletteColors.enumerated()), id: \.offset) { index, color in
                swatch(color, index: index).placed(in: layout.swatchRect(index, in: palette))
            }
        }
    }

    private func stepButton(_ symbol: String, hit: ToolbarHit.Kind) -> some View {
        let hovered = state.hovered == ToolbarHit(kind: hit)
        return Image(systemName: symbol)
            .font(.system(size: 11, weight: .bold))
            .foregroundStyle(.primary)
            .frame(width: ToolbarLayout.stepButton, height: ToolbarLayout.stepButton)
            .background(Circle().fill(Color.primary.opacity(hovered ? 0.14 : 0.06)))
            .scaleEffect(state.pressed == ToolbarHit(kind: hit) ? 0.9 : 1)
    }

    private var valueLabel: some View {
        let (name, value): (String, Double) = {
            switch state.tool {
            case .mosaic, .blur: return ("Strength", state.style.strength)
            case .text: return ("Size", state.style.fontSize)
            default: return ("Width", state.style.lineWidth)
            }
        }()
        return HStack(spacing: 4) {
            Text(L(name)).foregroundStyle(.secondary)
            Text("\(Int(value))").fontWeight(.semibold).contentTransition(.numericText(value: value))
        }
        .font(.system(size: 11.5, design: .rounded))
        .monospacedDigit()
        .animation(.snappy, value: value)
    }

    private func swatch(_ color: PixelColor, index: Int) -> some View {
        let current = color == state.style.color
        let hovered = state.hovered == ToolbarHit(kind: .swatch(index))
        return ZStack {
            if current {
                Circle().strokeBorder(Color.accentColor, lineWidth: 2)
            }
            Circle()
                .fill(Color(.sRGB, red: Double(color.red) / 255, green: Double(color.green) / 255,
                            blue: Double(color.blue) / 255))
                .overlay(Circle().strokeBorder(Color.primary.opacity(0.22), lineWidth: 0.5))
                .padding(current ? 4.5 : 3.5)
        }
        .scaleEffect(hovered && !current ? 1.12 : 1)
    }

    @ViewBuilder
    private var tooltip: some View {
        if let hit = state.tooltip, case .item(let index) = hit.kind {
            // Help texts are kept in English and looked up when shown.
            let help = L(layout.items[index].help)
            let anchor = layout.itemRects[index]
            Text(help)
                .font(.system(size: 11.5, weight: .medium))
                .lineLimit(1)
                .fixedSize()
                .padding(.horizontal, 10)
                .padding(.vertical, 4)
                .floatingSurface(in: Capsule(), withinWindow: true)
                .position(
                    x: min(max(anchor.midX, Self.estimatedWidth(help) / 2 + 2),
                           layout.size.width - Self.estimatedWidth(help) / 2 - 2),
                    y: state.tooltipAbove
                        ? ToolbarLayout.tipRoom / 2
                        : (state.tool != nil
                            ? layout.palette(colors: paletteColors.count).maxY : layout.bar.maxY)
                            + ToolbarLayout.tipRoom / 2)
                .transition(.opacity)
                .allowsHitTesting(false)
        }
    }
}

extension ToolbarContent {
    /// Close enough to keep the tooltip inside the toolbar's bounds.
    static func estimatedWidth(_ text: String) -> CGFloat {
        let font = NSFont.systemFont(ofSize: 11.5, weight: .medium)
        return ceil((text as NSString).size(withAttributes: [.font: font]).width) + 20
    }
}

private extension View {
    /// Puts a view on a rectangle of the toolbar layout.
    func placed(in rect: CGRect) -> some View {
        frame(width: rect.width, height: rect.height).position(x: rect.midX, y: rect.midY)
    }
}
