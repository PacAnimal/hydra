// mirrors Xlib, XInput2, XFixes, shape, XTest, XRandR, XScreenSaver and DPMS headers (<X11/*.h>, <X11/extensions/*.h>) and <poll.h>
// ReSharper disable InconsistentNaming
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Hydra.Platform.Linux;

internal static partial class NativeMethods
{
    private const string X11 = "libX11.so.6";
    private const string Xi = "libXi.so.6";
    private const string XFixes = "libXfixes.so.3";

    // -- event type constants --

    internal const int GenericEvent = 35;
    internal const int KeyPress = 2;
    internal const int KeyRelease = 3;
    internal const int PropertyNotify = 28;
    internal const int SelectionClear = 29;
    internal const int SelectionRequest = 30;
    internal const int SelectionNotify = 31;

    // -- property mode / event mask --

    internal const int PropModeReplace = 0;
    internal const int PropModeAppend = 2;
    internal const int PropertyNewValue = 0;
    internal const int PropertyDelete = 1;
    internal const nint AnyPropertyType = 0;
    internal const nint KeyPressMask = 1 << 0;
    internal const nint KeyReleaseMask = 1 << 1;
    internal const nint ExposureMask = 1 << 15;
    internal const nint StructureNotifyMask = 1 << 17;
    internal const int Expose = 12;
    internal const int ButtonPress = 4;
    internal const ulong XK_Escape = 0xff1b;
    internal const nint XA_WM_NORMAL_HINTS = 40;
    internal const nint XA_WM_SIZE_HINTS = 41;
    internal const nint XA_WM_CLASS = 67;
    // XSizeHints, as WM_NORMAL_HINTS holds it: its longs, and the flags for a position and a fixed size
    internal const int XSizeHintsLength = 18;
    internal const nint USPosition = 1 << 0;
    internal const nint PMinSize = 1 << 4;
    internal const nint PMaxSize = 1 << 5;
    // XWMHints, as WM_HINTS holds it: its longs, and the flag saying its input field is set
    internal const nint XA_WM_HINTS = 35;
    internal const int XWMHintsLength = 9;
    internal const nint InputHint = 1 << 0;
    internal const nint PropertyChangeMask = 1 << 22; // 0x400000

    // -- built-in atoms (no XInternAtom needed) --

    internal const nint XA_PRIMARY = 1;
    internal const nint XA_ATOM = 4;
    internal const nint XA_STRING = 31;

    // -- XI2 event type constants --

    internal const int XI_RawKeyPress = 13;
    internal const int XI_RawButtonPress = 15;
    internal const int XI_RawButtonRelease = 16;
    internal const int XI_RawMotion = 17;
    internal const int XI_HierarchyChanged = 11;

    // -- XI2 device constants --

    internal const int XIAllDevices = 0;
    internal const int XIAllMasterDevices = 1;

    // -- window class / attribute constants --

    internal const int InputOnly = 2;
    internal const ulong CWOverrideRedirect = 0x200;
    internal const ulong CWBackPixel = 0x2;
    internal const ulong CWBorderPixel = 0x8;
    internal const ulong CWColormap = 0x2000;
    internal const int TrueColor = 4;
    internal const int AllocNone = 0;

    // -- grab constants --

    internal const int GrabModeAsync = 1;
    internal const int GrabSuccess = 0;

    // -- event mask constants (for XGrabPointer) --

    internal const uint ButtonPressMask = 0x04;
    internal const uint ButtonReleaseMask = 0x08;
    internal const uint PointerMotionMask = 0x40;

    // -- modifier mask constants (X.h) --

    internal const uint ShiftMask = 0x01;
    internal const uint LockMask = 0x02;
    internal const uint ControlMask = 0x04;
    internal const uint Mod1Mask = 0x08;   // Alt
    internal const uint Mod2Mask = 0x10;   // NumLock
    internal const uint Mod3Mask = 0x20;   // ScrollLock (on standard desktop configurations)
    internal const uint Mod4Mask = 0x40;   // Super/Win
    internal const uint Mod5Mask = 0x80;   // AltGr (ISO_Level3_Shift)

    // -- time --

    internal const nuint CurrentTime = 0;

    // -- display --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XInitThreads();

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XOpenDisplay(string? displayName);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XCloseDisplay(nint display);

    // the largest request the server takes, in 4-byte units
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XMaxRequestSize(nint display);

    // the same with BIG-REQUESTS, 0 when the server lacks it
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XExtendedMaxRequestSize(nint display);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XDefaultRootWindow(nint display);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDefaultScreen(nint display);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDisplayWidth(nint display, int screen);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XDefaultVisual(nint display, int screen);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDefaultDepth(nint display, int screen);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XDefaultColormap(nint display, int screen);

    // nonzero when the screen has a visual of that depth and class
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XMatchVisualInfo(nint display, int screen, int depth, int @class, out XVisualInfo visualInfo);

    // a resource database value, such as Xft.dpi; owned by Xlib, never freed
    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XGetDefault(nint display, string program, string option);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDisplayHeight(nint display, int screen);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFlush(nint display);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XPending(nint display);

    // XEventsQueued modes. XPending is XEventsQueued(QueuedAfterFlush), which flushes the output
    // buffer and reads the socket on EVERY call — a write and a read per motion event if it drives
    // the event loop. QueuedAlready touches neither; QueuedAfterReading reads without flushing.
    internal const int QueuedAlready = 0;
    internal const int QueuedAfterReading = 1;

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XEventsQueued(nint display, int mode);

    // returns the file descriptor of the X11 connection — used with poll() for blocking event wait
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XConnectionNumber(nint display);

    // poll() — block until fd is readable or timeoutMs elapses (timeout -1 = block forever)
    internal const short POLLIN = 0x0001;
    internal const short POLLERR = 0x0008;
    internal const short POLLHUP = 0x0010;
    internal const short POLLNVAL = 0x0020;

    [LibraryImport("libc", EntryPoint = "poll")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int Poll(ref PollFd fds, nuint nfds, int timeoutMs);

    // -- events --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XNextEvent(nint display, out XEvent @event);

    // peeks at the next event without removing it from the queue — used to detect X11 auto-repeat
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XPeekEvent(nint display, out XEvent @event);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XGetEventData(nint display, ref XEvent cookie);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XFreeEventData(nint display, ref XEvent cookie);

    // -- XI2 --

    [LibraryImport(Xi)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XISelectEvents(nint display, nint window, ref XIEventMask mask, int numMasks);

    // returns an XIDeviceInfo array of numDevices, freed with XIFreeDeviceInfo; null for an unknown device
    [LibraryImport(Xi)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XIQueryDevice(nint display, int deviceid, out int numDevices);

    [LibraryImport(Xi)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XIFreeDeviceInfo(nint info);

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XQueryExtension(nint display, string name, out int majorOpcode, out int eventReturn, out int errorReturn);

    // -- pointer --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XQueryPointer(
        nint display, nint window,
        out nint rootReturn, out nint childReturn,
        out int rootX, out int rootY,
        out int winX, out int winY,
        out uint maskReturn);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XWarpPointer(
        nint display, nint srcWindow, nint destWindow,
        int srcX, int srcY, uint srcWidth, uint srcHeight,
        int destX, int destY);

    // -- window --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XCreateWindow(
        nint display, nint parent,
        int x, int y, uint width, uint height,
        uint borderWidth, int depth, uint @class,
        nint visual, ulong valueMask,
        ref XSetWindowAttributes attributes);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDestroyWindow(nint display, nint window);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XMapWindow(nint display, nint window);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XUnmapWindow(nint display, nint window);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XMoveWindow(nint display, nint window, int x, int y);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XRaiseWindow(nint display, nint window);

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XStoreName(nint display, nint window, string name);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XCreateColormap(nint display, nint window, nint visual, int alloc);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFreeColormap(nint display, nint colormap);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XCreatePixmap(nint display, nint drawable, uint width, uint height, uint depth);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFreePixmap(nint display, nint pixmap);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSetWindowBackgroundPixmap(nint display, nint window, nint pixmap);

    // repaints the whole window with its background
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XClearWindow(nint display, nint window);

    // -- graphics contexts --

    internal const int IncludeInferiors = 1;

    // values may be zero when valueMask is
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XCreateGC(nint display, nint drawable, nuint valueMask, nint values);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFreeGC(nint display, nint gc);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSetSubwindowMode(nint display, nint gc, int mode);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSetGraphicsExposures(nint display, nint gc, [MarshalAs(UnmanagedType.Bool)] bool exposures);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSetForeground(nint display, nint gc, nuint foreground);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFillRectangle(nint display, nint drawable, nint gc, int x, int y, uint width, uint height);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XCopyArea(nint display, nint source, nint destination, nint gc,
        int sourceX, int sourceY, uint width, uint height, int destinationX, int destinationY);

    // -- images --

    internal const int ZPixmap = 2;

    // an XImage*, XDestroyImage it
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XGetImage(nint display, nint drawable, int x, int y, uint width, uint height, nuint planeMask, int format);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nuint XGetPixel(nint image, int x, int y);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDestroyImage(nint image);

    // -- keyboard grab --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XGrabKeyboard(nint display, nint grabWindow,
        [MarshalAs(UnmanagedType.Bool)] bool ownerEvents,
        int pointerMode, int keyboardMode, nuint time);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XUngrabKeyboard(nint display, nuint time);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XGrabKey(nint display, int keycode, uint modifiers, nint grabWindow,
        [MarshalAs(UnmanagedType.Bool)] bool ownerEvents,
        int pointerMode, int keyboardMode);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XUngrabKey(nint display, int keycode, uint modifiers, nint grabWindow);

    // PointerRoot: redirect focus to pointer root (dismisses transient grabs from menus/popups)
    internal static readonly nint PointerRoot = new(1);
    internal const int RevertToPointerRoot = 1;

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSetInputFocus(nint display, nint focus, int revertTo, nuint time);

    // -- pointer grab --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XGrabPointer(nint display, nint grabWindow,
        [MarshalAs(UnmanagedType.Bool)] bool ownerEvents,
        uint eventMask, int pointerMode, int keyboardMode,
        nint confineWindow, nint cursor, nuint time);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XUngrabPointer(nint display, nuint time);

    // -- cursor (XFixes) --

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XFixesHideCursor(nint display, nint window);

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XFixesShowCursor(nint display, nint window);

    // -- selection owner changes (XFixes) --

    internal const int XFixesSelectionNotify = 0;
    internal const nuint XFixesSetSelectionOwnerNotifyMask = 1;

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XFixesQueryExtension(nint display, out int eventBase, out int errorBase);

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XFixesSelectSelectionInput(nint display, nint window, nint selection, nuint eventMask);

    // -- window shapes (XFixes regions, <X11/extensions/shape.h> kinds) --

    internal const int ShapeBounding = 0;
    internal const int ShapeInput = 2;

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XFixesCreateRegion(nint display, XRectangle[] rectangles, int count);

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XFixesDestroyRegion(nint display, nint region);

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XFixesSetWindowShapeRegion(nint display, nint window, int shapeKind, int xOffset, int yOffset, nint region);

    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XFixesCreateRegionFromWindow(nint display, nint window, int shapeKind);

    // XRectangle*, XFree it
    [LibraryImport(XFixes)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XFixesFetchRegion(nint display, nint region, out int count);

    // -- XTest input injection --

    private const string XTest = "libXtst.so.6";

    [LibraryImport(XTest)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XTestFakeKeyEvent(nint display, uint keycode, [MarshalAs(UnmanagedType.Bool)] bool isPress, nuint delay);

    [LibraryImport(XTest)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XTestFakeButtonEvent(nint display, uint button, [MarshalAs(UnmanagedType.Bool)] bool isPress, nuint delay);

    [LibraryImport(XTest)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XTestFakeMotionEvent(nint display, int screenNumber, int x, int y, nuint delay);

    [LibraryImport(XTest)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XTestFakeRelativeMotionEvent(nint display, int dx, int dy, nuint delay);

    // allow XTest events to work even during active grabs (fullscreen games use XGrabPointer/Keyboard)
    [LibraryImport(XTest)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XTestGrabControl(nint display, [MarshalAs(UnmanagedType.Bool)] bool impervious);

    // -- Xkb keyboard --

    // returns heap-allocated XModifierKeymap* — caller must XFreeModifiermap
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XGetModifierMapping(nint display);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFreeModifiermap(nint modmap);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong XkbKeycodeToKeysym(nint display, uint keycode, int group, int level);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint XKeysymToKeycode(nint display, ulong keysym);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDisplayKeycodes(nint display, out int minKeycodesReturn, out int maxKeycodesReturn);

    // returns heap-allocated KeySym* (ulong array) of length keycodeCount * keysymsPerKeycode — caller must XFree
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XGetKeyboardMapping(nint display, uint firstKeycode, int keycodeCount, out int keysymsPerKeycode);

    // keysyms array length must equal keysymsPerKeycode * numCodes
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XChangeKeyboardMapping(nint display, int firstKeycode, int keysymsPerKeycode, ulong[] keysyms, int numCodes);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSync(nint display, [MarshalAs(UnmanagedType.Bool)] bool discard);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XSetErrorHandler(nint handler);

    // XkbUseCoreKbd = 0x0100 (use the core keyboard device)
    internal const uint XkbUseCoreKbd = 0x0100;

    // returns 0 on success; fills stateReturn.Group with the effective keyboard group (layout index)
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XkbGetState(nint display, uint deviceSpec, out XkbStateRec stateReturn);

    // returns the flag's new value; supportedReturn is whether the server can honour it
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XkbSetDetectableAutoRepeat(nint display, [MarshalAs(UnmanagedType.Bool)] bool detectable,
        [MarshalAs(UnmanagedType.Bool)] out bool supportedReturn);

    // fills a 32-byte bitmap, bit k of byte k/8 set while keycode k is down
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XQueryKeymap(nint display, [Out] byte[] keysReturn);

    // -- XRandR multi-monitor enumeration --

    private const string XRandR = "libXrandr.so.2";

    // returns nint (XRRScreenResources*) or nint.Zero. The server's current state, no probe of the outputs:
    // XRRGetScreenResources probes every connector, which blocks the whole server (0.85 s for a disconnected
    // DisplayPort on i915). The server updates this state itself on hotplug.
    [LibraryImport(XRandR)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XRRGetScreenResourcesCurrent(nint display, nint window);

    // returns nint (XRROutputInfo*) or nint.Zero
    [LibraryImport(XRandR)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XRRGetOutputInfo(nint display, nint resources, nint output);

    // returns nint (XRRCrtcInfo*) or nint.Zero
    [LibraryImport(XRandR)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XRRGetCrtcInfo(nint display, nint resources, nint crtc);

    [LibraryImport(XRandR)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XRRFreeScreenResources(nint resources);

    [LibraryImport(XRandR)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XRRFreeOutputInfo(nint outputInfo);

    [LibraryImport(XRandR)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void XRRFreeCrtcInfo(nint crtcInfo);

    // -- screensaver extension (libXss) --

    private const string Xss = "libXss.so.1";

    [LibraryImport(Xss)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XScreenSaverQueryExtension(nint display, out int eventBase, out int errorBase);

    // returns heap-allocated XScreenSaverInfo* — caller must XFree
    [LibraryImport(Xss)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XScreenSaverAllocInfo();

    // returns 0 on failure; fills saver_info in-place
    [LibraryImport(Xss)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XScreenSaverQueryInfo(nint display, nint drawable, nint saverInfo);

    // XScreenSaverInfo.state, when the saver is running
    internal const int ScreenSaverOn = 1;

    // -- screensaver control (libX11) --

    // mode: ScreenSaverActive=1, ScreenSaverReset=0
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XForceScreenSaver(nint display, int mode);

    internal const int ScreenSaverActive = 1;
    internal const int ScreenSaverReset = 0;

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XResetScreenSaver(nint display);

    // -- DPMS extension (libXext) --

    private const string XExt = "libXext.so.6";

    [LibraryImport(XExt)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DPMSQueryExtension(nint display, out int eventBase, out int errorBase);

    [LibraryImport(XExt)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DPMSCapable(nint display);

    // power_level: DPMSModeOn=0, DPMSModeStandby=1, DPMSModeSuspend=2, DPMSModeOff=3
    // state: true=DPMS enabled, false=disabled
    [LibraryImport(XExt)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DPMSInfo(nint display, out ushort powerLevel, [MarshalAs(UnmanagedType.Bool)] out bool state);

    [LibraryImport(XExt)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int DPMSForceLevel(nint display, ushort level);

    internal const ushort DPMSModeOn = 0;
    internal const ushort DPMSModeStandby = 1;

    // -- XFree --

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XFree(nint data);

    // -- clipboard / selection --

    // a char* the caller frees with XFree
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XGetAtomName(nint display, nint atom);

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XInternAtom(nint display, string atomName, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSetSelectionOwner(nint display, nint selection, nint owner, nuint time);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XGetSelectionOwner(nint display, nint selection);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XConvertSelection(nint display, nint selection, nint target, nint property, nint requestor, nuint time);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XSendEvent(nint display, nint window, [MarshalAs(UnmanagedType.Bool)] bool propagate, nint eventMask, ref XEvent ev);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XSelectInput(nint display, nint window, nint eventMask);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint XCreateSimpleWindow(nint display, nint parent, int x, int y, uint width, uint height, uint borderWidth,
        nint border, nint background);

    // format=8: text/binary data; nelements = byte count
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, byte[] data, int nelements);

    // format=32: atom arrays; nelements = atom count
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, nint[] data, int nelements);

    // longLength is in 32-bit units; prop must be XFree'd by caller
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XGetWindowProperty(nint display, nint window, nint property,
        nint longOffset, nint longLength, [MarshalAs(UnmanagedType.Bool)] bool delete,
        nint reqType, out nint actualType, out int actualFormat, out nint nitems,
        out nint bytesAfter, out nint prop);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XDeleteProperty(nint display, nint window, nint property);

    // -- window stacking and focus --

    internal const int IsViewable = 2;
    internal const int InputOutput = 1;
    internal const int RevertToParent = 2;
    internal const int ClientMessage = 33;
    internal const nint SubstructureNotifyMask = 1 << 19;
    internal const nint SubstructureRedirectMask = 1 << 20;
    internal const nint XA_WINDOW = 33;
    internal const nint XA_CARDINAL = 6;

    // children are bottom to top; XFree it
    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XQueryTree(nint display, nint window, out nint root, out nint parent, out nint children, out uint nchildren);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XGetWindowAttributes(nint display, nint window, out XWindowAttributes attributes);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool XTranslateCoordinates(nint display, nint src, nint dest, int srcX, int srcY, out int destX, out int destY, out nint child);

    [LibraryImport(X11)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int XGetInputFocus(nint display, out nint focus, out int revertTo);
}

// XWindowAttributes — 136 bytes on LP64; only the fields read here
[StructLayout(LayoutKind.Explicit, Size = 136)]
internal struct XWindowAttributes
{
    [FieldOffset(0)] internal int X;
    [FieldOffset(4)] internal int Y;
    [FieldOffset(8)] internal int Width;
    [FieldOffset(12)] internal int Height;
    [FieldOffset(20)] internal int Depth;
    [FieldOffset(40)] internal int Class;
    [FieldOffset(92)] internal int MapState;
    [FieldOffset(120)] internal int OverrideRedirect;
}

// XkbStateRec — filled by XkbGetState; only Group (effective layout index) is used here
[StructLayout(LayoutKind.Sequential)]
internal struct XkbStateRec
{
    public byte Group;
    public byte LockedGroup;
    public ushort BaseGroup;
    public ushort LatchedGroup;
    public byte Mods;
    public byte BaseMods;
    public byte LatchedMods;
    public byte LockedMods;
    public byte CompatState;
    public byte GrabMods;
    public byte CompatGrabMods;
    public byte LookupMods;
    public byte CompatLookupMods;
    public byte Pad;
    public ushort PtrButtons;
}

// struct pollfd for use with poll()
[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    internal int Fd;
    internal short Events;
    internal short Revents;
}

// XEvent union — 192 bytes on 64-bit LP64 (24 longs).
// explicit layout covers only the fields we access; all others are padding.
[StructLayout(LayoutKind.Explicit, Size = 192)]
internal struct XEvent
{
    [FieldOffset(0)] internal int Type;

    // XButtonEvent fields: the pointer within the window; the button is at XKeyKeycode's offset
    [FieldOffset(64)] internal int XButtonX;
    [FieldOffset(68)] internal int XButtonY;
    [FieldOffset(84)] internal uint XButtonButton;

    // XKeyEvent fields (for standard KeyPress/KeyRelease events)
    [FieldOffset(80)] internal uint XKeyState;     // modifier mask
    [FieldOffset(84)] internal uint XKeyKeycode;   // hardware keycode

    // XGenericEventCookie fields (for XI2 raw events)
    [FieldOffset(32)] internal int XCookieExtension;
    [FieldOffset(36)] internal int XCookieEvType;
    [FieldOffset(48)] internal nint XCookieData;   // void* filled by XGetEventData

    // common header fields (all X events share these at the same offsets on LP64)
    [FieldOffset(8)] internal nuint Serial;
    [FieldOffset(16)] internal int SendEvent;
    [FieldOffset(24)] internal nint EventDisplay;
    [FieldOffset(32)] internal nint EventWindow;   // "window" field present in most event types

    // XSelectionRequestEvent (type = SelectionRequest = 30) — LP64 offsets
    [FieldOffset(32)] internal nint SelectionRequestOwner;
    [FieldOffset(40)] internal nint SelectionRequestRequestor;
    [FieldOffset(48)] internal nint SelectionRequestSelection;
    [FieldOffset(56)] internal nint SelectionRequestTarget;
    [FieldOffset(64)] internal nint SelectionRequestProperty;
    [FieldOffset(72)] internal nuint SelectionRequestTime;

    // XSelectionEvent (type = SelectionNotify = 31) — LP64 offsets
    [FieldOffset(32)] internal nint SelectionNotifyRequestor;
    [FieldOffset(40)] internal nint SelectionNotifySelection;
    [FieldOffset(48)] internal nint SelectionNotifyTarget;
    [FieldOffset(56)] internal nint SelectionNotifyProperty;
    [FieldOffset(64)] internal nuint SelectionNotifyTime;

    // XSelectionClearEvent (type = SelectionClear = 29) — selection at offset 40
    [FieldOffset(40)] internal nint SelectionClearSelection;

    // XFixesSelectionNotifyEvent (type = XFixes event base + XFixesSelectionNotify) — LP64 offsets
    [FieldOffset(48)] internal nint FixesSelectionOwner;
    [FieldOffset(56)] internal nint FixesSelectionSelection;
    [FieldOffset(72)] internal nuint FixesSelectionTimestamp;   // when the owner took it, which the notice is for

    // XClientMessageEvent (type = ClientMessage = 33) — LP64 offsets; window is EventWindow at 32, data.l from 56
    [FieldOffset(40)] internal nint ClientMessageType;
    [FieldOffset(48)] internal int ClientMessageFormat;
    [FieldOffset(56)] internal nint ClientMessageData0;
    [FieldOffset(64)] internal nint ClientMessageData1;
    [FieldOffset(72)] internal nint ClientMessageData2;

    // XPropertyEvent (type = PropertyNotify = 28) — LP64 offsets
    // window field reuses EventWindow at offset 32
    [FieldOffset(40)] internal nint PropertyNotifyAtom;
    [FieldOffset(48)] internal nuint PropertyNotifyTime;
    [FieldOffset(56)] internal int PropertyNotifyState;
}

// passed to XISelectEvents — deviceid, mask_len, and a pointer to the event mask bytes
[StructLayout(LayoutKind.Sequential)]
internal struct XIEventMask
{
    internal int DeviceId;
    internal int MaskLen;
    internal nint Mask;   // byte* to the bitmask array
}

// XIDeviceInfo on 64-bit LP64: int deviceid [0], (pad [4]), char* name [8], int use [16], int attachment [20],
// int enabled [24], int num_classes [28], XIAnyClassInfo** classes [32]; 40 bytes. Only the name is read.
[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XIDeviceInfo
{
    [FieldOffset(0)] internal int DeviceId;
    [FieldOffset(8)] internal nint Name;   // char*
}

// XSetWindowAttributes — 112 bytes on 64-bit LP64; only the fields set here
[StructLayout(LayoutKind.Explicit, Size = 112)]
internal struct XSetWindowAttributes
{
    [FieldOffset(8)] internal nuint BackgroundPixel;
    [FieldOffset(24)] internal nuint BorderPixel;
    [FieldOffset(88)] internal int OverrideRedirect;
    [FieldOffset(96)] internal nint Colormap;
}

// XVisualInfo — 64 bytes on LP64; only the fields read here
[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct XVisualInfo
{
    [FieldOffset(0)] internal nint Visual;
    [FieldOffset(20)] internal int Depth;
}

// XRectangle
[StructLayout(LayoutKind.Sequential)]
internal struct XRectangle
{
    internal short X;
    internal short Y;
    internal ushort Width;
    internal ushort Height;
}

// XIRawEvent layout on 64-bit LP64:
// int type [0], ulong serial [8], int send_event [16], Display* display [24],
// int extension [32], int evtype [36], ulong time [40], int deviceid [48],
// int sourceid [52], int detail [56], int flags [60],
// XIValuatorState: int mask_len [64], (pad [68]), uchar* mask [72], double* values [80],
// double* raw_values [88]
//
// values = accelerated deltas (after libinput / Xorg pointer acceleration)
// raw_values = unprocessed hardware deltas (ignores acceleration)
[StructLayout(LayoutKind.Explicit)]
internal struct XIRawEvent
{
    [FieldOffset(52)] internal int SourceId;
    [FieldOffset(56)] internal int Detail;
    [FieldOffset(64)] internal int ValuatorsMaskLen;
    [FieldOffset(72)] internal nint ValuatorsMask;    // unsigned char*
    [FieldOffset(80)] internal nint ValuatorValues;   // double* — post-acceleration deltas
    [FieldOffset(88)] internal nint RawValues;        // double* — pre-acceleration deltas
}
