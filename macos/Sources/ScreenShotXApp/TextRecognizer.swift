import AppKit
import Vision

/// Reads the text, QR codes and barcodes in an image (spec 01, 1.10). All of
/// it happens on this Mac.
enum TextRecognizer {
    /// Calls back on the main thread with the lines of text top to bottom,
    /// followed by the payload of every code found. Empty when there is
    /// nothing to read.
    static func recognize(_ image: CGImage, completion: @escaping (String) -> Void) {
        DispatchQueue.global(qos: .userInitiated).async {
            let text = VNRecognizeTextRequest()
            text.recognitionLevel = .accurate
            text.usesLanguageCorrection = true
            text.automaticallyDetectsLanguage = true
            let codes = VNDetectBarcodesRequest()
            let handler = VNImageRequestHandler(cgImage: image, options: [:])
            do {
                try handler.perform([text, codes])
            } catch {
                Log.error("Text recognition failed: \(error)")
            }
            var lines: [String] = []
            // Vision's origin is bottom-left; sort top to bottom, then left to
            // right for fragments on the same line.
            let observations = (text.results ?? []).sorted {
                if abs($0.boundingBox.midY - $1.boundingBox.midY) > min($0.boundingBox.height, $1.boundingBox.height) / 2 {
                    return $0.boundingBox.midY > $1.boundingBox.midY
                }
                return $0.boundingBox.minX < $1.boundingBox.minX
            }
            for observation in observations {
                if let candidate = observation.topCandidates(1).first { lines.append(candidate.string) }
            }
            for code in codes.results ?? [] {
                if let payload = code.payloadStringValue, !lines.contains(payload) { lines.append(payload) }
            }
            let result = lines.joined(separator: "\n")
            // Counts only: what was read never goes into the log.
            Log.info("Text recognition: \(text.results?.count ?? 0) lines, \(codes.results?.count ?? 0) codes")
            DispatchQueue.main.async { completion(result) }
        }
    }
}
