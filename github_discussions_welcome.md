# 👋 Welcome to Color Delta Key Discussions!

Hey there! Thanks for checking out **Color Delta Key** — a professional chroma keyer plugin for Paint.NET.

This is the place to ask questions, share results, suggest features, or just say hi.

## 🎬 What is this?

Color Delta Key brings broadcast-quality green/blue screen removal to Paint.NET. It's the same algorithm family used by DaVinci Resolve's Delta Keyer and Nuke's keying nodes — but in a free image editor you already know.

Unlike the magic wand or flood fill tools, this plugin produces **continuous alpha** — shadows become semi-transparent, edges stay smooth, and you get compositing-ready results.

## 🚀 Getting Started

1. Grab the DLL from [Releases](../../releases)
2. Drop it in your Paint.NET Effects folder
3. Restart Paint.NET → **Effects > Color > Color Delta Key**
4. Drag the crosshair onto your background color
5. Done!

See the [README](../../blob/main/README.md) for detailed instructions and tips.

## 💬 Discussion Categories

### 🙋 Q&A
Having trouble getting a good key? Post your settings and (if possible) a sample image — we'll help you dial it in.

### 💡 Feature Requests
Got an idea for a new control, computation mode, or workflow improvement? Let us know. Some things on our radar:
- Detail preservation curve (exponent-based alpha shaping)
- Saturation floor slider for HSV mode
- Edge feathering / matte shrink
- Batch processing support

### 🖼️ Show & Tell
Share your before/after results! We love seeing what people do with this — AI art compositing, product photography, video frame extraction, whatever.

### 🐛 Bug Reports
Something not working right? Please include:
- Your Paint.NET version
- The Delta Computation mode you were using (RGB or HSV)
- Your slider settings (screenshot of the dialog is ideal)
- What you expected vs. what happened

## 🤝 Contributing

Pull requests welcome! The codebase is small and well-structured:
- `DeltaKeyerMath.cs` — pure math, no dependencies, easy to test
- `FloodFillEngine.cs` — BFS traversal, straightforward
- `ColorDeltaKeyEffect.cs` — Paint.NET UI wiring

See [`_PROJECT_STRUCTURE.md`](../../blob/main/_PROJECT_STRUCTURE.md) for the full developer guide.

## 📝 A Note on the Algorithm

If you've used DaVinci Resolve's Delta Keyer, the concepts map directly:

| Resolve | This Plugin |
|---------|-------------|
| Eyedropper sample | Sample Point crosshair |
| Clean Background | Clean Background slider |
| Clean Foreground | Clean Foreground slider |
| Spill Suppression | Spill Suppression checkbox + strength |

The main difference: Resolve processes video frames at 24+ fps. We process single still images, so we can afford slightly more expensive computation without worrying about real-time performance.

---

*Built by [Artificial Necessity](https://artificialnecessity.com) — making tools that don't exist yet.*