# ImageMacro features

Every function of **ImageMacro** in [DeviceMacro](README.md), and what each does. It edits images and screenshots, and makes and reads QR codes and barcodes, and everything happens on this computer.

Other lists: [DeviceMacro](FEATURES-DEVICEMACRO.md) · [Macro Recorder](FEATURES-MACRO-RECORDER.md) · [MacroPad](FEATURES-MACROPAD.md) · [ClipMacro](FEATURES-CLIPMACRO.md) · [VideoMacro](FEATURES-VIDEOMACRO.md) · [SoundMacro](README.md#soundmacro) · [VoiceMacro](README.md#voicemacro) · [Supported devices](SUPPORTED-DEVICES.md)

![An image open in ImageMacro with the curves tool](docs/images/imagemacro.png)

**On this page**

- [Start](#start) · [Tools](#tools) · [Menus](#menus) · [QR codes](#qr-codes) · [Barcodes](#barcodes) · [How they work](#how-they-work)

## Tools

| Tool | What it does |
| --- | --- |
| Move selected pixels (V) | Moves the picture: the selected part, the whole layer or a mark, and changes its size from the small squares. |
| Pan (H) | Moves the view, and nothing in the image. The space bar and the middle mouse button do the same with any tool. |
| Select a box (M), Select an ellipse, Lasso (L) | Select a part. What you then do changes only that part. Buttons above the image choose whether the new part takes the place of the old selection, is added to it, is taken away from it, or leaves only what is in both or in one of them. A box and an ellipse can have any size, a fixed size or a fixed shape. |
| Magic wand (W) | Selects what has nearly the same color. Drag the small square to start from another place. |
| Move selection (D) | Moves only the selected area or changes its size, and leaves the picture as it is. |
| Crop (C) | Keeps only what is inside the box, in any shape or in a fixed one such as 16 : 9. |
| Pick a color (I) | Takes a color from the image. |
| Brush (B), Eraser (E) | Paint and erase, with size, hardness and opacity. The eraser is round or a box. |
| Fill (G) | Fills what has nearly the same color. |
| Text (T) | Click the image and write straight on it. The frame moves the text, its squares change the width and the size, and the round handle turns it. Buttons for bold, italic, underline and strikethrough, and Ctrl+B, Ctrl+I and Ctrl+U while you write. They and the color change only a word when you choose it first. |
| Arrow (A), Line (K), Box (R), Ellipse (O), Numbered step (N), Speech bubble, Highlighter (Q) | Mark things on the image. Each mark is a layer, so it can be moved and changed later. A numbered step is a circle, box, triangle, hexagon, star, heart, gear, check mark, X, question mark, exclamation mark, an arrow in one of eight directions, or only the number. |
| Shapes (U) | 29 shapes in five groups: basic shapes, polygons and stars, arrows, callouts and symbols such as a check mark, a gear and a heart. They are lines or filled, can be turned, and look to where they are dragged. |
| Blur and pixelate (P) | Hides a part of the image for good. **Pen** draws over it, **Box** hides a box, and **Layer** changes the whole layer or the selected part, with a slider for the strength and a button to apply it. |
| Clone stamp (S) | Copies one place over another. |
| Repair brush (J) | Takes away spots, scratches and small things. |
| Gradient (F) | Drag from one color to another, along a line or in a circle from the middle. It can also fade out, so that what is below shows, and on a mask it hides the layer little by little. |

## Start

When no image is open, big buttons open, make, paste or capture one, and the images that you had open before are below them as small pictures.

## Menus

| Function | What it does |
| --- | --- |
| File > New | Asks the size, which is that of the copied image when there is one on the clipboard. It has ready sizes for computers, TVs, phones, tablets, social media, streaming, app stores and printing. A star puts a size on the **Favorites** page. |
| File > Open, Save, Save as | Opens PNG, JPG, WebP, BMP, GIF and ICO, and saves PNG, JPG, WebP and BMP. An ImageMacro file (.imagemacro) keeps the layers. |
| File > Make a QR code or barcode | Makes a [QR code](#qr-codes) or a [barcode](#barcodes). |
| File > Read a QR code or barcode | Reads the codes in the open image, on the screen or in a file. Choosing any tool closes it, and the code maker too, which first asks about a code that is not saved. |
| File > Export | Chooses the format, size and quality, and shows how big the file will be. |
| File > Capture a part of the screen, Capture the whole screen | Takes a screenshot straight into the editor. |
| File > Capture while scrolling (Ctrl+Alt+C) | Draw the part of a web page or a list that scrolls. It is scrolled to its end, and the pictures are joined into one long image. Leave the mouse alone meanwhile: Esc or moving the mouse stops it and keeps what was captured. |
| Advanced > Find private information | Finds e-mail addresses, phone numbers, card and account numbers, personal identity codes, IP addresses, passwords and codes in the image, and your own words such as names. You choose which to hide, and with what: a black box, squares or blur. It uses the text recognition of Windows on your computer, and nothing is sent anywhere. Always check the result yourself. |
| File > Make a GIF | A short animation of image files, the layers of the open image, or at most 20 seconds of a video. Choose how long each image shows, or how many images a video has in a second. It plays in the window as it will be in the file. Save it, or put it straight on a Stream Deck key. For Discord it is made smaller until it is at most 10 MB. |
| Edit > Settings and shortcuts | **General**: the folder (Pictures\Screenshots at first) and the file type (PNG at first) for saving, and what happens when an image that is not saved is closed: ask, save, save as or don't save. **Screenshots**: save the file, open ImageMacro, or both, with a folder and a file type of their own, and ImageMacro can open minimized. |
| Shortcuts in every program | A part of the screen, the whole screen and capturing while scrolling can have a shortcut that works in every program and game while DeviceMacro is running. **Win + Shift + S** can open ImageMacro instead of Windows' own tool. The picture is copied too, so you can paste it at once. Set them in **Settings > Shortcuts > ImageMacro** on the home page. |
| File > To a Stream Deck key | Puts the image, or the selected part, on a key. |
| File > Make a macro that finds this | Makes a macro that looks for the image, or the selected part, on the screen and moves the mouse there. |
| File > Convert files | Makes copies of many images in another format or size. |
| Edit | Undo, redo, cut, copy, paste, delete and fill. |
| Many layers | Each layer has a check box. Shift and a click chooses all between two layers, Ctrl and a click one more, and Ctrl+A all of them after a click on the list (Ctrl+Shift+A always). The chosen layers are moved, copied, deleted, hidden and joined together, and their color, thickness and opacity change together. |
| History | A list of what was done, above the layers, with Undo and Redo below it. A click goes back to how the image was then, or forward again. Drag the gap between the list and the layers to give one of them more room. |
| Edit > Settings and shortcuts | Changes the shortcut of every tool and menu line, and what happens when an image is pasted or dropped. The shortcuts are on the home page in **Settings > Shortcuts > ImageMacro** too. |
| View > Rulers, Guides | Rulers at the top and the left edge. Drag a guide from them to the image, move it later with the move tool, and drag it back to take it away. Two guides in the middle come from the menu. |
| View > Grid | Lines on the image in the size that you choose. They and the guides are not in the ready file. |
| View > Stick to edges | What you move or make bigger stops at the edges and the middles of the image and the other layers, at guides and at the grid, and a line shows where. Hold Ctrl to go past them. |
| Select | Everything, nothing, the other parts, or a soft edge for the selection. |
| Image | Crop, trim, size, room around the image, turning, mirroring and joining all layers. |
| Adjust | Brightness, contrast, colors, automatic light, black and white, sepia, inverting, sharpening, blurring, pixelating and round corners. |
| Adjust > Shadow, glow and border | Puts them around the chosen layer, text or mark. They show at once, follow what is on the layer, and can be changed or turned off later. The same button is below the layers. |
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

## Barcodes

| Function | What it does |
| --- | --- |
| Kind of code | Code 128, EAN-13, EAN-8, UPC-A, Code 39, Code 93, ITF, Codabar, Data Matrix, PDF417 and Aztec. |
| Text of the code | What is in it. The last number of EAN and UPC codes is counted for you. |
| Looks | The text under the bars, the height of the bars, the width and the colors. |
| Copy, Add as a layer, Open in the editor, PNG, SVG, PDF | The same as for QR codes. |

## How they work

- **After a crash or a power cut** a bar at the top tells which images were not saved, and **Open** brings them back with their layers. **Delete** throws them away. The copies are on this computer, are written a few seconds after a change, and are deleted when the image is saved or closed.
- **Tabs:** each image is on a tab with an undo of its own. The X closes it, the button below the X takes it to a window of its own, and tabs can be dragged into another order.
- **Pasting and dropping** opens the image when nothing is open. Otherwise ImageMacro asks: a new tab, this image with a bigger canvas, this image with its canvas as it is, or a new window.
- **The canvas** gets bigger or smaller from the white squares around the image. New room is see-through.
- **Layers** are on the right, the highest first. The eye hides one, two clicks rename it, dragging moves it up or down, and below the list are its opacity and how it mixes with the ones under it.
- **See-through parts** show as small gray squares. JPG and BMP can't have them, so ImageMacro asks for a background when you save. **Automatic** continues the background that is left around the image. When there is none, it is white, or black behind a light image. **Choose a color** takes your own. PNG and WebP stay see-through.
- **Masks:** click the mask's picture beside the layer. The brush then shows and the eraser hides parts of the layer. Click the layer's own picture to paint on the image again.
- **Removing the background** downloads a network of 168 MB from GitHub the first time. After that it works without the internet, and the image never leaves the computer. When a text or another mark is chosen, the background of the image below it is removed.
- **QR codes** are made on this computer and never stop working, because the content is in the code itself and no service stands between. For the same reason the content can't be changed after the code is made. ImageMacro reads each code itself and warns if it can't, or if phones may have trouble with its colors. Try a code with your own phone before you print many of them.
- **Ctrl+N, O, S, W, Z, Y, X, C, V, A, D** work as in other programs. **Ctrl+Shift+C** captures a part of the screen and **Ctrl+Shift+Q** makes a QR code. **[** and **]** change the size of the brush.
