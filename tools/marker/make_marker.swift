// Generates the Smarak AR image marker.
//
//   swift tools/marker/make_marker.swift
//
// Outputs:
//   SmarakAR/Assets/Markers/SmarakMarker.png   reference image for ARKit (180 x 135 mm at 300 dpi)
//   markers/SmarakMarker_A4.pdf                print this at 100% / Actual size
//
// The pattern is seeded, so re-running gives the same image. It is a dense, asymmetric,
// multi-scale collage in a Taj-inspired palette (marble, red sandstone, jade, lapis, gold):
// lots of corners and edges, no repetition, no large blank areas, which is what ARKit's
// image tracker needs. If you change the size, update MarkerBuilder.k_MarkerWidthMetres too.

import AppKit
import CoreGraphics
import Foundation

let widthMM = 180.0, heightMM = 135.0, dpi = 300.0
let pxW = Int((widthMM / 25.4 * dpi).rounded()), pxH = Int((heightMM / 25.4 * dpi).rounded())
let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)

struct RNG { // xorshift64*, fixed seed
    var s: UInt64 = 0x5A3A_2026_1118_0001
    mutating func next() -> Double {
        s ^= s >> 12; s ^= s << 25; s ^= s >> 27
        return Double((s &* 2685821657736338717) >> 11) / Double(1 << 53)
    }
    mutating func r(_ a: Double, _ b: Double) -> Double { a + (b - a) * next() }
}
var rng = RNG()

func rgb(_ hex: UInt32) -> CGColor {
    CGColor(red: CGFloat((hex >> 16) & 0xFF) / 255, green: CGFloat((hex >> 8) & 0xFF) / 255,
            blue: CGFloat(hex & 0xFF) / 255, alpha: 1)
}
let palette: [CGColor] = [0x1B1A18, 0xF2EEE6, 0x9C3D2A, 0x2F6B4F, 0x24457A, 0xD2A64A, 0x7A756D, 0xE4D3B0, 0x5B2418].map(rgb)

func drawPattern(_ c: CGContext, _ w: Double, _ h: Double) {
    c.setFillColor(rgb(0xE4D3B0)); c.fill(CGRect(x: 0, y: 0, width: w, height: h))
    let mm = w / widthMM
    // Large to small: big blocks first so later detail breaks up every flat area.
    let layers: [(count: Int, minMM: Double, maxMM: Double)] = [(40, 25, 60), (160, 10, 25), (500, 4, 10), (900, 2, 4)]
    for layer in layers {
        for _ in 0..<layer.count {
            let x = rng.r(-0.05, 1.05) * w, y = rng.r(-0.05, 1.05) * h
            let size = rng.r(layer.minMM, layer.maxMM) * mm
            var col = palette[Int(rng.r(0, Double(palette.count)))]
            c.saveGState()
            c.translateBy(x: x, y: y); c.rotate(by: rng.r(0, .pi * 2))
            let kind = Int(rng.r(0, 6))
            switch kind {
            case 0: c.setFillColor(col); c.fillEllipse(in: CGRect(x: -size / 2, y: -size / 2, width: size, height: size * rng.r(0.5, 1)))
            case 1: c.setFillColor(col); c.fill(CGRect(x: -size / 2, y: -size / 4, width: size, height: size * rng.r(0.2, 0.7)))
            case 2: // triangle
                c.setFillColor(col); c.beginPath()
                c.move(to: CGPoint(x: -size / 2, y: -size / 2)); c.addLine(to: CGPoint(x: size / 2, y: -size * rng.r(0.1, 0.5)))
                c.addLine(to: CGPoint(x: rng.r(-0.3, 0.3) * size, y: size / 2)); c.closePath(); c.fillPath()
            case 3: // stroke / stem
                col = palette[Int(rng.r(0, 2))] // dark or marble for contrast
                c.setStrokeColor(col); c.setLineWidth(max(1.5, size * rng.r(0.06, 0.15))); c.setLineCap(.round)
                c.beginPath(); c.move(to: CGPoint(x: -size, y: 0))
                c.addCurve(to: CGPoint(x: size, y: rng.r(-0.5, 0.5) * size),
                           control1: CGPoint(x: -size / 3, y: rng.r(-1, 1) * size), control2: CGPoint(x: size / 3, y: rng.r(-1, 1) * size))
                c.strokePath()
            case 4: // ring
                c.setStrokeColor(col); c.setLineWidth(max(1.5, size * 0.15))
                c.strokeEllipse(in: CGRect(x: -size / 2, y: -size / 2, width: size, height: size))
            default: // petal / leaf (pietra dura flavour)
                c.setFillColor(col); c.beginPath(); c.move(to: CGPoint(x: -size / 2, y: 0))
                c.addQuadCurve(to: CGPoint(x: size / 2, y: 0), control: CGPoint(x: 0, y: size * 0.6))
                c.addQuadCurve(to: CGPoint(x: -size / 2, y: 0), control: CGPoint(x: 0, y: -size * 0.15)); c.fillPath()
            }
            c.restoreGState()
        }
    }
}

// 1. Reference PNG.
let cs = CGColorSpace(name: CGColorSpace.sRGB)!
let bmp = CGContext(data: nil, width: pxW, height: pxH, bitsPerComponent: 8, bytesPerRow: 0, space: cs,
                    bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
drawPattern(bmp, Double(pxW), Double(pxH))
let image = bmp.makeImage()!
let pngURL = root.appendingPathComponent("SmarakAR/Assets/Markers/SmarakMarker.png")
try FileManager.default.createDirectory(at: pngURL.deletingLastPathComponent(), withIntermediateDirectories: true)
let rep = NSBitmapImageRep(cgImage: image)
rep.size = NSSize(width: widthMM / 25.4 * 72, height: heightMM / 25.4 * 72) // records 300 dpi
try rep.representation(using: .png, properties: [:])!.write(to: pngURL)

// 2. A4 print sheet (points: 1 mm = 72 / 25.4).
let pt = 72.0 / 25.4
let pdfURL = root.appendingPathComponent("markers/SmarakMarker_A4.pdf")
try FileManager.default.createDirectory(at: pdfURL.deletingLastPathComponent(), withIntermediateDirectories: true)
var page = CGRect(x: 0, y: 0, width: 210 * pt, height: 297 * pt)
let pdf = CGContext(pdfURL as CFURL, mediaBox: &page, nil)!
pdf.beginPDFPage(nil)
NSGraphicsContext.current = NSGraphicsContext(cgContext: pdf, flipped: false)

func text(_ s: String, x: Double, y: Double, size: Double, bold: Bool = false, centred: Bool = true) {
    let font = bold ? NSFont.boldSystemFont(ofSize: size) : NSFont.systemFont(ofSize: size)
    let str = NSAttributedString(string: s, attributes: [.font: font, .foregroundColor: NSColor.black])
    let w = str.size().width
    str.draw(at: NSPoint(x: centred ? x - w / 2 : x, y: y))
}

let mx = 15.0 * pt, my = 120.0 * pt // marker origin (bottom-left), 15 mm side margins
pdf.draw(image, in: CGRect(x: mx, y: my, width: widthMM * pt, height: heightMM * pt))

text("Smarak · AR marker", x: 105 * pt, y: 270 * pt, size: 22, bold: true)
text("Point the Smarak app at the pattern. Keep it flat, matte and unfolded.", x: 105 * pt, y: 262 * pt, size: 10)

// Arrow under the marker: the Taj's front faces this edge (towards the viewer).
let ax = 105 * pt, ay = my - 6 * pt
pdf.setFillColor(rgb(0x1B1A18)); pdf.beginPath()
pdf.move(to: CGPoint(x: ax, y: ay - 14 * pt)); pdf.addLine(to: CGPoint(x: ax - 8 * pt, y: ay - 4 * pt))
pdf.addLine(to: CGPoint(x: ax - 3 * pt, y: ay - 4 * pt)); pdf.addLine(to: CGPoint(x: ax - 3 * pt, y: ay))
pdf.addLine(to: CGPoint(x: ax + 3 * pt, y: ay)); pdf.addLine(to: CGPoint(x: ax + 3 * pt, y: ay - 4 * pt))
pdf.addLine(to: CGPoint(x: ax + 8 * pt, y: ay - 4 * pt)); pdf.closePath(); pdf.fillPath()
text("Stand on this side. The Taj Mahal faces you.", x: 105 * pt, y: ay - 22 * pt, size: 11)

// Print check: 100 mm ruler.
let rx = 55 * pt, ry = 60 * pt
pdf.setStrokeColor(rgb(0x1B1A18)); pdf.setLineWidth(1)
pdf.stroke(CGRect(x: rx, y: ry, width: 100 * pt, height: 4 * pt))
for i in 0...10 {
    let x = rx + Double(i) * 10 * pt
    pdf.move(to: CGPoint(x: x, y: ry)); pdf.addLine(to: CGPoint(x: x, y: ry + (i % 5 == 0 ? 8 : 6) * pt))
}
pdf.strokePath()
text("Print at 100% / Actual size (not \"Fit to page\").", x: 105 * pt, y: ry - 9 * pt, size: 10, bold: true)
text("This bar must measure 100 mm, and the pattern 180 mm wide. If not, update the marker size in MarkerBuilder.",
     x: 105 * pt, y: ry - 16 * pt, size: 9)

NSGraphicsContext.current = nil
pdf.endPDFPage(); pdf.closePDF()
print("PNG \(pxW)x\(pxH) -> \(pngURL.path)\nPDF -> \(pdfURL.path)")
