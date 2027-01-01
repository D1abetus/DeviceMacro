# ImageMacro features

Every function of **ImageMacro** in [DeviceMacro](README.md), and what each does. It edits images and screenshots and makes QR codes, and everything happens on this computer.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [Macro Recorder](FEATURES-MACRO-RECORDER.md) · [ClipMacro](FEATURES-CLIPMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

**On this page**

- [Tools](#tools) · [Menus](#menus) · [QR codes](#qr-codes) · [How they work](#how-they-work)

## Tools

| Tool | What it does |
| --- | --- |
| Move (V) | Moves a layer, a mark or the selected part, and changes its size from the small squares. |
| Hand (H) | Drags the view. The space bar and the middle mouse button do the same with any tool. |
| Select a box (M), Select an ellipse, Lasso (L) | Select a part. What you then do changes only that part. |
| Magic wand (W) | Selects what has nearly the same color. |
| Crop (C) | Keeps only what is inside the box, in any shape or in a fixed one such as 16 : 9. |
| Pick a color (I) | Takes a color from the image. |
| Brush (B), Eraser (E) | Paint and erase, with size, hardness and opacity. |
| Fill (G) | Fills what has nearly the same color. |
| Text (T), Arrow (A), Line (K), Box (R), Ellipse (O), Numbered step (N), Speech bubble, Highlighter (Q) | Mark things on the image. Each mark is a layer, so it can be moved and changed later. |
| Blur, Pixelate (P) | Hide a part of the image for good. |
| Clone stamp (S) | Copies one place over another. |
| Repair brush (J) | Takes away spots, scratches and small things. |

## Menus

| Function | What it does |
| --- | --- |
| File > New, Open, Save, Save as | Opens PNG, JPG, WebP, BMP, GIF and ICO, and saves PNG, JPG, WebP and BMP. An ImageMacro file (.imagemacro) keeps the layers. |
| File > QR code | Makes a [QR code](#qr-codes). |
| File > Export | Chooses the format, size and quality, and shows how big the file will be. |
| File > Capture a part of the screen, Capture the whole screen | Takes a screenshot straight into the editor. |
| File > To a Stream Deck key | Puts the image, or the selected part, on a key. |
| File > Make a macro that finds this | Makes a macro that looks for the image, or the selected part, on the screen and moves the mouse there. |
| File > Convert files | Makes copies of many images in another format or size. |
| Edit | Undo, redo, cut, copy, paste, delete and fill. What is pasted or dropped goes on a layer of its own. |
| Select | Everything, nothing, the other parts, or a soft edge for the selection. |
| Image | Crop, trim, size, room around the image, turning, mirroring and joining all layers. |
| Adjust | Brightness, contrast, colors, automatic light, black and white, sepia, inverting, sharpening, blurring, pixelating and round corners. |
| Advanced > Curves, Levels | Change the light and the colors exactly, and show it on the image at once. |
| Advanced > Remove the background | Finds the main thing in the image and hides the rest with a mask. |
| Advanced > Add a mask | Hides parts of a layer without deleting them. |

## QR codes

| Function | What it does |
| --- | --- |
| Content | A link, text, email, phone number, text message, contact, Wi-Fi, place on a map, event or cryptocurrency payment. |
| Colors | Ready looks, one color or a blend of two, another color for the corners, and a background that can be see-through. |
| Shapes | Eight shapes for the squares, and six for the rings in the corners and for what is inside them. |
| Logo | A ready picture, an image file or the image that is open, in the middle of the code. |
| Size | The side in pixels, the empty edge, and how much of the code can be hidden before it can't be read. |
| Open in the editor, Add as a layer | Takes the code to the editor, alone or on top of the open image. |
| Copy (Ctrl+C) | Copies the code as an image, to paste in another program. |
| PNG, SVG, PDF | Save the code straight to a file. SVG and PDF stay sharp in every size. |

## How they work

- **Layers** are on the right, the highest first. The eye hides one, two clicks rename it, and below the list are its opacity and how it mixes with the ones under it.
- **See-through parts** show as small gray squares. JPG and BMP can't have them, so ImageMacro asks for a background when you save. **Automatic** continues the background that is left around the image. When there is none, it is white, or black behind a light image. **Choose a color** takes your own. PNG and WebP stay see-through.
- **Masks:** click the mask's picture beside the layer. The brush then shows and the eraser hides parts of the layer. Click the layer's own picture to paint on the image again.
- **Removing the background** downloads a network of 168 MB from GitHub the first time. After that it works without the internet, and the image never leaves the computer.
- **QR codes** are made on this computer and never stop working, because the content is in the code itself and no service stands between. For the same reason the content can't be changed after the code is made. ImageMacro reads each code itself and warns if it can't, or if phones may have trouble with its colors. Try a code with your own phone before you print many of them.
- **Ctrl+N, O, S, W, Z, Y, X, C, V, A, D** work as in other programs. **Ctrl+Shift+C** captures a part of the screen and **Ctrl+Shift+Q** makes a QR code. **[** and **]** change the size of the brush.
