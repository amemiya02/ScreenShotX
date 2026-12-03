import AppKit
import ScreenShotXCore

/// The stroke size, colour and strength last used with each tool. Shared by
/// the capture screen and every pin, and kept across launches (spec 02, 2.5).
enum AnnotationStyles {
    static var byTool: [AnnotationTool: AnnotationStyle] = [:] {
        didSet { if byTool != oldValue { onChange?() } }
    }
    static var onChange: (() -> Void)?

    static func style(for tool: AnnotationTool) -> AnnotationStyle {
        byTool[tool] ?? AnnotationStyle.defaultStyle(for: tool)
    }
}

/// The annotation state of one image: the chosen tool, the finished shapes and
/// the one being drawn (spec 02). Used by the capture screen and by pins.
///
/// Points are in the image's own space: points from its top-left corner, y
/// down.
final class AnnotationEditor {
    private(set) var tool: AnnotationTool?
    var document = AnnotationDocument() {
        didSet { onChange() }
    }
    /// The shape being drawn right now.
    private(set) var draft: Annotation?
    private var draftAnchor: CGPoint = .zero
    var onChange: () -> Void = {}
    /// Lets the owner commit a text field that is still being edited.
    var commitPendingText: (() -> Void)?

    var currentStyle: AnnotationStyle {
        guard let tool else { return AnnotationStyle() }
        return AnnotationStyles.style(for: tool)
    }

    /// Everything to draw: finished annotations plus the one in progress.
    var visibleAnnotations: [Annotation] {
        draft.map { document.annotations + [$0] } ?? document.annotations
    }

    /// Ends whatever is being drawn or typed.
    func finishPending() {
        commitPendingText?()
        commitDraft()
    }

    /// Chooses a tool. Choosing the active tool again puts it away when
    /// `toggle` is set, which is what a click on its button does.
    func select(_ newTool: AnnotationTool?, toggle: Bool = true) {
        finishPending()
        tool = (toggle && tool == newTool) ? nil : newTool
        onChange()
    }

    /// Tab: the other shape behind the same key.
    func selectSibling() {
        guard let sibling = tool?.sibling else { return }
        select(sibling, toggle: false)
    }

    func setColor(_ color: PixelColor) {
        guard let tool else { return }
        var style = currentStyle
        style.color = color
        AnnotationStyles.byTool[tool] = style
        onChange()
    }

    /// The wheel and the size keys: stroke width, font size or effect
    /// strength, whichever the tool has.
    func adjustSize(steps: Int) {
        guard let tool else { return }
        var style = currentStyle
        switch tool {
        case .mosaic, .blur: style.strength = min(max(style.strength + Double(steps), 2), 60)
        case .text: style.fontSize = min(max(style.fontSize + Double(steps), 8), 200)
        default: style = style.adjustingLineWidth(steps: steps)
        }
        AnnotationStyles.byTool[tool] = style
        onChange()
    }

    func undo() {
        commitPendingText?()
        document.undo()
    }

    func redo() { document.redo() }

    func addText(_ text: String, at point: CGPoint) {
        document.add(Annotation(tool: .text, style: currentStyle, points: [point], text: text))
    }

    func translate(dx: CGFloat, dy: CGFloat) {
        document.translate(dx: dx, dy: dy)
        draftAnchor = CGPoint(x: draftAnchor.x + dx, y: draftAnchor.y + dy)
        if var current = draft {
            current.points = current.points.map { CGPoint(x: $0.x + dx, y: $0.y + dy) }
            draft = current
        }
    }

    // MARK: Drawing with the mouse

    /// Mouse down at `point`. Text is not handled here: it needs a text field,
    /// which the owning view provides.
    func begin(at point: CGPoint) {
        guard let tool, tool != .text else { return }
        if tool == .number {
            document.add(
                Annotation(tool: .number, style: currentStyle, points: [point], text: String(document.nextNumber)))
            return
        }
        draftAnchor = point
        draft = Annotation(tool: tool, style: currentStyle, points: [point, point])
        onChange()
    }

    /// Mouse dragged. The shape is kept inside `bounds`.
    func drag(to point: CGPoint, shift: Bool, within bounds: CGRect) {
        guard var current = draft else { return }
        var target = CGPoint(
            x: min(max(point.x, bounds.minX), bounds.maxX), y: min(max(point.y, bounds.minY), bounds.maxY))
        if current.tool.isFreehand {
            if shift, current.points.count >= 2 {
                // Shift turns the stroke into a straight segment from the
                // last free point.
                current.points[current.points.count - 1] = target
            } else {
                current.points.append(target)
            }
        } else {
            if shift { target = AnnotationGeometry.constrained(target, from: draftAnchor, tool: current.tool) }
            current.points[1] = target
        }
        draft = current
        onChange()
    }

    var isDrawing: Bool { draft != nil }

    func end() {
        guard draft != nil else { return }
        commitDraft()
    }

    private func commitDraft() {
        guard var finished = draft else { return }
        draft = nil
        if finished.tool.isFreehand {
            finished.points = AnnotationGeometry.thinned(finished.points, minimumDistance: 1.5)
        }
        if !document.add(finished) { onChange() }
    }
}

/// The text field used to type a text annotation, shared by the capture
/// screen and pins (spec 02, 2.4).
final class AnnotationTextEntry: NSObject, NSTextFieldDelegate {
    private var field: NSTextField?
    private var annotationPoint: CGPoint = .zero
    private weak var host: NSView?
    /// Receives the text and the point it was started at, in annotation space.
    var onCommit: ((String, CGPoint) -> Void)?
    /// Called whenever typing ends, with or without text, however it ended.
    var onEnd: (() -> Void)?

    var isEditing: Bool { field != nil }

    /// - Parameters:
    ///   - viewPoint: where the text starts, in the host view's coordinates.
    ///   - annotationPoint: the same place in annotation space.
    ///   - scale: view points per annotation point (a zoomed pin).
    func begin(in view: NSView, at viewPoint: CGPoint, annotationPoint: CGPoint, style: AnnotationStyle, scale: CGFloat) {
        commit()
        var shown = style
        shown.fontSize = style.fontSize * Double(scale)
        let attributes = AnnotationRenderer.textAttributes(for: shown)
        let field = NSTextField(string: "")
        field.isBordered = false
        field.drawsBackground = false
        field.focusRingType = .none
        field.font = attributes[.font] as? NSFont
        field.textColor = attributes[.foregroundColor] as? NSColor
        field.delegate = self
        field.cell?.wraps = false
        field.cell?.isScrollable = true
        // The field's text sits 2 pt inside its frame; offset so the committed
        // text lands exactly where it was typed.
        field.frame = CGRect(
            x: viewPoint.x - 2, y: viewPoint.y, width: max(40, view.bounds.maxX - viewPoint.x),
            height: CGFloat(shown.fontSize) * 1.4)
        view.addSubview(field)
        view.window?.makeFirstResponder(field)
        self.field = field
        self.annotationPoint = annotationPoint
        host = view
    }

    func commit() {
        guard let field else { return }
        self.field = nil
        onEnd?()
        // Read the text from the live editor, then end editing explicitly.
        // Removing a field that is still being edited leaves its field editor
        // behind as first responder, and every later key press goes nowhere.
        let text = field.currentEditor()?.string ?? field.stringValue
        field.abortEditing()
        let host = self.host
        host?.window?.makeFirstResponder(host)
        field.removeFromSuperview()
        // Again on the next turn: when this runs from inside the field's own
        // command handling, the text system may still adjust the responder.
        DispatchQueue.main.async { [weak self] in
            guard let self, self.field == nil, let host, host.window?.firstResponder !== host else { return }
            host.window?.makeFirstResponder(host)
        }
        if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { onCommit?(text, annotationPoint) }
    }

    /// The editing shortcuts a menu bar would normally provide. The app has
    /// none while the capture screen is up, so they are routed by hand.
    func performKeyEquivalent(_ event: NSEvent) -> Bool {
        guard isEditing, event.type == .keyDown else { return false }
        let flags = event.modifierFlags.intersection([.command, .shift, .option, .control])
        let action: Selector?
        switch (event.keyCode, flags) {
        case (KeyCode.v, [.command]): action = #selector(NSText.paste(_:))
        case (KeyCode.c, [.command]): action = #selector(NSText.copy(_:))
        case (7, [.command]): action = #selector(NSText.cut(_:))
        case (KeyCode.a, [.command]): action = #selector(NSText.selectAll(_:))
        case (KeyCode.z, [.command]): action = Selector(("undo:"))
        case (KeyCode.z, [.command, .shift]): action = Selector(("redo:"))
        default: action = nil
        }
        guard let action else { return false }
        NSApp.sendAction(action, to: nil, from: self)
        return true
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        // Return and Esc both end the text; Esc must not leave the capture
        // screen while typing (spec 02, 2.4).
        if selector == #selector(NSResponder.insertNewline(_:)) || selector == #selector(NSResponder.cancelOperation(_:)) {
            commit()
            return true
        }
        return false
    }
}
