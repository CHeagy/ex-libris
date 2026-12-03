#!/usr/bin/env swift
// Builds every app icon asset from the square artwork in Design/AppIcons:
//   light.png  the default icon (no name)
//   named.png  with "Ex Libris" under the artwork
//   dark.png   dark version
// Run from the repository root:  swift scripts/make-icons.swift
// Then regenerate the project (xcodegen) if asset folders were added.

import AppKit

let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
let sources = root.appendingPathComponent("Design/AppIcons")
let assets = root.appendingPathComponent("ExLibris/Assets.xcassets")

func load(_ name: String) -> CGImage {
    let url = sources.appendingPathComponent("\(name).png")
    guard let image = NSImage(contentsOf: url)?.cgImage(forProposedRect: nil, context: nil, hints: nil) else {
        fatalError("Missing \(url.path)")
    }
    return image
}

func context(_ size: Int, opaque: Bool) -> CGContext {
    CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0,
              space: CGColorSpace(name: CGColorSpace.sRGB)!,
              bitmapInfo: opaque ? CGImageAlphaInfo.noneSkipLast.rawValue : CGImageAlphaInfo.premultipliedLast.rawValue)!
}

func write(_ image: CGImage, to url: URL) {
    try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
    let rep = NSBitmapImageRep(cgImage: image)
    try! rep.representation(using: .png, properties: [:])!.write(to: url)
}

func writeJSON(_ json: String, to url: URL) {
    try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
    try! json.write(to: url, atomically: true, encoding: .utf8)
}

/// The artwork filling a square: what iOS wants (it rounds the corners itself). No transparency.
func square(_ art: CGImage, size: Int) -> CGImage {
    let ctx = context(size, opaque: true)
    ctx.interpolationQuality = .high
    ctx.draw(art, in: CGRect(x: 0, y: 0, width: size, height: size))
    return ctx.makeImage()!
}

/// A Mac-style icon: the artwork in a rounded square on Apple's 1024 grid (824 body), with a soft shadow.
func macIcon(_ art: CGImage, size: Int) -> CGImage {
    let ctx = context(size, opaque: false)
    ctx.interpolationQuality = .high
    let scale = CGFloat(size) / 1024
    let body = CGRect(x: 100, y: 100, width: 824, height: 824).applying(CGAffineTransform(scaleX: scale, y: scale))
    let path = CGPath(roundedRect: body, cornerWidth: 185 * scale, cornerHeight: 185 * scale, transform: nil)
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -10 * scale), blur: 20 * scale, color: CGColor(gray: 0, alpha: 0.3))
    ctx.addPath(path)
    ctx.setFillColor(CGColor(gray: 0, alpha: 1))
    ctx.fillPath()
    ctx.restoreGState()
    ctx.addPath(path)
    ctx.clip()
    ctx.draw(art, in: body)
    return ctx.makeImage()!
}

/// The Apple Watch icon. watchOS masks it to a circle, which would clip the headphones, so the
/// artwork is drawn smaller over its own background colours (one column of it, stretched across),
/// fading out at the edge so the two meet without a seam.
func watchIcon(_ art: CGImage, size: Int) -> CGImage {
    let ctx = context(size, opaque: true)
    ctx.interpolationQuality = .high
    let column = art.cropping(to: CGRect(x: art.width / 100, y: 0, width: 1, height: art.height))!
    ctx.draw(column, in: CGRect(x: 0, y: 0, width: size, height: size))
    let inner = Int(Double(size) * 0.84)
    let side = CGFloat(inner)
    let gray = CGColorSpaceCreateDeviceGray()
    let mask = CGContext(data: nil, width: inner, height: inner, bitsPerComponent: 8, bytesPerRow: 0,
                         space: gray, bitmapInfo: CGImageAlphaInfo.none.rawValue)!
    let fade = CGGradient(colorsSpace: gray, colors: [CGColor(gray: 1, alpha: 1), CGColor(gray: 0, alpha: 1)] as CFArray,
                          locations: [0, 1])!
    let centre = CGPoint(x: side / 2, y: side / 2)
    mask.drawRadialGradient(fade, startCenter: centre, startRadius: side * 0.37, endCenter: centre, endRadius: side * 0.5,
                            options: [.drawsBeforeStartLocation])
    let rect = CGRect(x: CGFloat(size - inner) / 2, y: CGFloat(size - inner) / 2, width: side, height: side)
    ctx.clip(to: rect, mask: mask.makeImage()!)
    ctx.draw(art, in: rect)
    return ctx.makeImage()!
}

/// Light on the upper left, dark on the lower right: the preview for "match the system".
func diagonal(_ light: CGImage, _ dark: CGImage, size: Int) -> CGImage {
    let ctx = context(size, opaque: true)
    ctx.interpolationQuality = .high
    let rect = CGRect(x: 0, y: 0, width: size, height: size)
    ctx.draw(light, in: rect)
    ctx.beginPath()
    ctx.move(to: CGPoint(x: size, y: size))
    ctx.addLine(to: CGPoint(x: size, y: 0))
    ctx.addLine(to: CGPoint(x: 0, y: 0))
    ctx.closePath()
    ctx.clip()
    ctx.draw(dark, in: rect)
    return ctx.makeImage()!
}

let light = load("light"), named = load("named"), dark = load("dark")
let auto = diagonal(light, dark, size: 1024)

// iPhone home screen icons. AppIcon is the default; the others are alternates picked in Settings.
// Each set names its dark-mode version explicitly, so iOS shows the artwork as drawn instead of
// darkening it itself. Only "Automatic" changes in dark mode.
func iosIconSet(_ name: String, _ art: CGImage, darkVariant: CGImage? = nil) {
    let dir = assets.appendingPathComponent("\(name).appiconset")
    write(square(art, size: 1024), to: dir.appendingPathComponent("icon-1024.png"))
    write(square(darkVariant ?? art, size: 1024), to: dir.appendingPathComponent("icon-1024-dark.png"))
    let images = [
        #"{ "filename" : "icon-1024.png", "idiom" : "universal", "platform" : "ios", "size" : "1024x1024" }"#,
        #"{ "appearances" : [ { "appearance" : "luminosity", "value" : "dark" } ], "filename" : "icon-1024-dark.png", "idiom" : "universal", "platform" : "ios", "size" : "1024x1024" }"#,
    ]
    writeJSON("""
    {
      "images" : [
        \(images.joined(separator: ",\n    "))
      ],
      "info" : { "author" : "xcode", "version" : 1 }
    }

    """, to: dir.appendingPathComponent("Contents.json"))
}

iosIconSet("AppIcon", light)
iosIconSet("AppIconNamed", named)
iosIconSet("AppIconDark", dark)
iosIconSet("AppIconAuto", light, darkVariant: dark)

// The Mac app's icon, at every size macOS asks for.
let macDir = assets.appendingPathComponent("AppIconMac.appiconset")
for size in [16, 32, 64, 128, 256, 512, 1024] {
    write(macIcon(light, size: size), to: macDir.appendingPathComponent("mac-\(size).png"))
}

// The Apple Watch app's icon (one size; watchOS scales it).
let watchDir = root.appendingPathComponent("ExLibrisWatch/Assets.xcassets/AppIcon.appiconset")
write(watchIcon(light, size: 1024), to: watchDir.appendingPathComponent("icon-1024.png"))
writeJSON("""
{
  "images" : [
    { "filename" : "icon-1024.png", "idiom" : "universal", "platform" : "watchos", "size" : "1024x1024" }
  ],
  "info" : { "author" : "xcode", "version" : 1 }
}

""", to: watchDir.appendingPathComponent("Contents.json"))

// Pictures for the icon picker in Settings, and the Dock icons the Mac app switches between.
func imageSet(_ name: String, _ image: CGImage) {
    let dir = assets.appendingPathComponent("\(name).imageset")
    write(image, to: dir.appendingPathComponent("\(name).png"))
    writeJSON("""
    {
      "images" : [ { "filename" : "\(name).png", "idiom" : "universal" } ],
      "info" : { "author" : "xcode", "version" : 1 }
    }

    """, to: dir.appendingPathComponent("Contents.json"))
}

imageSet("IconPreviewLight", square(light, size: 240))
imageSet("IconPreviewNamed", square(named, size: 240))
imageSet("IconPreviewDark", square(dark, size: 240))
imageSet("IconPreviewAuto", square(auto, size: 240))
imageSet("MacIconLight", macIcon(light, size: 512))
imageSet("MacIconNamed", macIcon(named, size: 512))
imageSet("MacIconDark", macIcon(dark, size: 512))

print("Icons written to \(assets.path)")
