// mirrors CoreGraphics, CoreFoundation, ApplicationServices, Carbon, IOKit, SystemConfiguration, CoreAudio and objc runtime headers
// ReSharper disable InconsistentNaming
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Hydra.Platform.MacOs;

internal static partial class NativeMethods
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    internal const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    internal const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    // -- event tap constants --

    internal const int KCGHidEventTap = 0;
    internal const int KCGHeadInsertEventTap = 0;
    internal const int KCGEventTapOptionDefault = 0;
    internal const ulong KCGEventMaskForAllEvents = ~0UL;
    internal const int KCGEventTapDisabledByTimeout = unchecked((int)0xFFFFFFFE);
    internal const int KCGEventTapDisabledByUserInput = unchecked((int)0xFFFFFFFD);
    internal const int KCGEventLeftMouseDown = 1;
    internal const int KCGEventLeftMouseUp = 2;
    internal const int KCGEventRightMouseDown = 3;
    internal const int KCGEventRightMouseUp = 4;
    internal const int KCGEventMouseMoved = 5;
    internal const int KCGEventLeftMouseDragged = 6;
    internal const int KCGEventRightMouseDragged = 7;
    internal const int KCGEventOtherMouseDragged = 27;
    internal const int KCGEventScrollWheel = 22;
    internal const int KCGEventOtherMouseDown = 25;
    internal const int KCGEventOtherMouseUp = 26;

    // CGEventField values for mouse click state, movement deltas, and button number
    internal const int KCGMouseEventClickState = 1;
    internal const int KCGMouseEventDeltaX = 4;
    internal const int KCGMouseEventDeltaY = 5;
    internal const int KCGMouseEventButtonNumber = 3;
    internal const int KCGScrollWheelEventDeltaAxis1 = 11;        // integer line delta, vertical (positive = up)
    internal const int KCGScrollWheelEventDeltaAxis2 = 12;        // integer line delta, horizontal (positive = left, opposite the wire)
    internal const int KCGScrollWheelEventFixedPtDeltaAxis1 = 93; // 16.16 fixed-point line delta, vertical
    internal const int KCGScrollWheelEventFixedPtDeltaAxis2 = 94; // 16.16 fixed-point line delta, horizontal
    internal const int KCGScrollWheelEventIsContinuous = 88;      // 0 = discrete mouse wheel, 1 = continuous (trackpad)

    // -- CoreGraphics private APIs (CGS) --

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int CGSMainConnectionID();

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int CGSSetConnectionProperty(int cid, int targetCid, nint key, nint value);

    // -- CoreFoundation: string + boolean --

    [LibraryImport(CoreFoundation, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFStringCreateWithCString(nint allocator, string str, uint encoding);

    internal const uint KCFStringEncodingUtf8 = 0x08000100;

    // -- ApplicationServices --

    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool AXIsProcessTrustedWithOptions(nint options);

    // -- ApplicationServices: accessibility elements, to raise one window of another app --

    internal const int KAXErrorSuccess = 0;
    internal const int KAXValueCGPointType = 1;
    internal const int KAXValueCGSizeType = 2;

    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint AXUIElementCreateApplication(int pid);

    // value is a CFTypeRef the caller releases
    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AXUIElementCopyAttributeValue(nint element, nint attribute, out nint value);

    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AXUIElementSetAttributeValue(nint element, nint attribute, nint value);

    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AXUIElementPerformAction(nint element, nint action);

    // seconds; caps how long a call to an app that has stopped answering blocks
    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AXUIElementSetMessagingTimeout(nint element, float timeoutInSeconds);

    [LibraryImport(ApplicationServices)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool AXValueGetValue(nint value, int theType, out CGPoint valuePtr);

    // -- CoreGraphics: display --

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint CGMainDisplayID();

    // -- CoreGraphics: the window list, front to back --

    internal const uint KCGWindowListOptionOnScreenOnly = 1;
    internal const uint KCGWindowListExcludeDesktopElements = 16;
    internal const int KCFNumberSInt32Type = 3;

    // a CFArray of CFDictionary the caller releases
    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool CGRectMakeWithDictionaryRepresentation(nint dict, out CGRect rect);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool CFNumberGetValue(nint number, int theType, out int valuePtr);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint CGDisplayIsBuiltin(uint display);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial CGRect CGDisplayBounds(uint display);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial int CGGetActiveDisplayList(uint maxDisplays, uint* activeDisplays, out uint displayCount);

    // online includes displays that are asleep or mirrored; active ones are drawable, so a slept panel is online only
    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial int CGGetOnlineDisplayList(uint maxDisplays, uint* onlineDisplays, out uint displayCount);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint CGDisplayIsAsleep(uint display);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int CGDisplayHideCursor(uint display);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int CGDisplayShowCursor(uint display);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int CGAssociateMouseAndMouseCursorPosition([MarshalAs(UnmanagedType.Bool)] bool connected);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CGCursorIsVisible();

    // -- CoreGraphics: cursor --

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int CGWarpMouseCursorPosition(CGPoint point);

    // setting near-zero prevents CGWarpMouseCursorPosition from resetting the acceleration curve
    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGSetLocalEventsSuppressionInterval(double seconds);

    // -- CoreGraphics: keyboard event types and fields --

    internal const int KCGEventKeyDown = 10;
    internal const int KCGEventKeyUp = 11;
    internal const int KCGEventFlagsChanged = 12;

    internal const int KCGKeyboardEventKeycode = 9;
    internal const int KCGKeyboardEventAutorepeat = 8;  // 1 on OS auto-repeat key-down events

    // CGEventFlags modifier mask bits
    internal const ulong KCGEventFlagMaskAlphaShift = 0x00010000; // caps lock
    internal const ulong KCGEventFlagMaskShift = 0x00020000;
    internal const ulong KCGEventFlagMaskControl = 0x00040000;
    internal const ulong KCGEventFlagMaskAlternate = 0x00080000; // option/alt
    internal const ulong KCGEventFlagMaskCommand = 0x00100000;
    internal const ulong KCGEventFlagMaskNumericPad = 0x00200000;
    internal const ulong KCGEventFlagMaskSecondaryFn = 0x00800000; // fn/function key flag

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong CGEventGetFlags(nint eventRef);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGEventSetFlags(nint eventRef, ulong flags);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGEventSetType(nint eventRef, int eventType);

    // kCGEventSourceStateCombinedSessionState = 0: posted events update the session-level modifier
    // tracking, which is what [NSEvent modifierFlags] (class method) reads.
    internal const int KCGEventSourceStateCombinedSessionState = 0;

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGEventSourceCreate(int stateId);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong CGEventSourceFlagsState(int stateId);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool CGEventSourceButtonState(int stateId, uint button);

    // kCGEventSourceStateHIDSystemState = 1: the hardware's own state, which no event tap changes
    internal const int KCGEventSourceStateHidSystemState = 1;

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool CGEventSourceKeyState(int stateId, ushort key);

    // -- CoreGraphics: event creation and injection --

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGEventCreateKeyboardEvent(nint source, ushort virtualKey, [MarshalAs(UnmanagedType.Bool)] bool keyDown);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGEventCreateMouseEvent(nint source, int mouseType, CGPoint mouseCursorPosition, int mouseButton);

    // never the variadic CGEventCreateScrollWheelEvent: Apple's arm64 passes variadic arguments on the stack, which a P/Invoke can't
    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGEventCreateScrollWheelEvent2(nint source, int units, uint wheelCount, int wheel1, int wheel2, int wheel3);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGEventPost(int tap, nint eventRef);

    // create a blank event (used to query current cursor position before relative move)
    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGEventCreate(nint source);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGEventSetIntegerValueField(nint eventRef, int field, long value);

    // set double delta field — required for some 3D apps that read CGEventGetDoubleValueField (barrier/deskflow comment)
    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGEventSetDoubleValueField(nint eventRef, int field, double value);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial void CGEventKeyboardSetUnicodeString(nint eventRef, nuint stringLength, ushort* unicodeString);

    // -- CoreGraphics: events (read) --

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial long CGEventGetIntegerValueField(nint eventRef, int field);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CGEventTapCreate(
        int tap, int place, int options,
        ulong eventsOfInterest,
        CGEventTapCallBack callback,
        nint userInfo);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial CGPoint CGEventGetLocation(nint eventRef);

    [LibraryImport(CoreGraphics)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CGEventTapEnable(nint tap, [MarshalAs(UnmanagedType.Bool)] bool enable);

    // -- CoreFoundation: run loop --

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFMachPortCreateRunLoopSource(nint allocator, nint port, nint order);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFRunLoopGetCurrent();

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFRunLoopAddSource(nint rl, nint source, nint mode);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFRunLoopRun();

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFRunLoopStop(nint rl);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFRelease(nint cf);

    internal static readonly nint KCFBooleanTrue = NativeHelpers.ReadSymbol(CoreFoundation, "kCFBooleanTrue");

    internal static readonly nint KCFRunLoopCommonModes = NativeHelpers.ReadSymbol(CoreFoundation, "kCFRunLoopCommonModes");

    // a 32-bit global in libSystem, not a function: calling its address as code crashes
    internal static readonly uint MachTaskSelf = (uint)Marshal.ReadInt32(NativeHelpers.SymbolAddress(LibSystem, "mach_task_self_"));

    // -- CoreFoundation: data --

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFDataGetBytePtr(nint theData);

    // -- Carbon: text input sources --

    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    internal static readonly nint KTISPropertyUnicodeKeyLayoutData = NativeHelpers.ReadSymbol(Carbon, "kTISPropertyUnicodeKeyLayoutData");

    [LibraryImport(Carbon)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint TISCopyCurrentKeyboardLayoutInputSource();

    // the Latin-capable layout macOS keeps alongside a non-Latin one, for resolving shortcut chars
    [LibraryImport(Carbon)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint TISCopyCurrentASCIICapableKeyboardLayoutInputSource();

    [LibraryImport(Carbon)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint TISGetInputSourceProperty(nint inputSource, nint propertyKey);

    // -- Carbon: UCKeyTranslate --

    // kUCKeyAction values
    internal const ushort KUCKeyActionDown = 0;

    [LibraryImport(Carbon)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial int UCKeyTranslate(
        nint keyLayoutPtr,
        ushort virtualKeyCode,
        ushort keyAction,
        uint modifierKeyState,
        uint keyboardType,
        uint keyTranslateOptions,
        ref uint deadKeyState,
        nuint maxStringLength,
        out nuint actualStringLength,
        ushort* unicodeString);

    // -- Carbon: keyboard type --

    [LibraryImport(Carbon)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte LMGetKbdType();

    // -- Objective-C runtime (used for NX_SYSDEFINED media key decoding and injection) --

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint sel_registerName(string str);

    // receiver + selector → nint (no arguments, returns object)
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint objc_msgSend_noarg(nint obj, nint sel);

    // receiver + selector + one nint argument → nint (used for class method calls with one arg)
    [LibraryImport(ObjC)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint objc_msgSend(nint obj, nint sel, nint arg);

    // receiver + selector + nuint index → nint (for NSArray objectAtIndex:)
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint objc_msgSend_nuint(nint obj, nint sel, nuint arg);

    // receiver + selector → long (used for NSInteger return values)
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial long objc_msgSend_long(nint obj, nint sel);

    // receiver + selector → uint (for NSNumber unsignedIntValue)
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint objc_msgSend_uint(nint obj, nint sel);

    // receiver + selector → double (for NSTimeInterval return values like keyRepeatDelay)
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial double objc_msgSend_double(nint obj, nint sel);

    // receiver + selector + two nint args → nint (used for NSPasteboard setString:forType: and setData:forType:)
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint objc_msgSend_2arg(nint obj, nint sel, nint arg1, nint arg2);

    // receiver + selector + pointer + nuint → nint (used for [NSData dataWithBytes:length:])
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial nint objc_msgSend_ptr_nuint(nint obj, nint sel, void* ptr, nuint length);

    // [NSEvent otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:]
    // used to inject NX_SYSDEFINED media key events (volume, brightness, eject, play/next/prev).
    // CGPoint doubles go into fp registers on both arm64 (AAPCS HFA) and x86_64 (SysV SSE).
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint objc_msgSend_NSEvent_otherEvent(
        nint cls, nint sel,
        ulong type,
        CGPoint location,
        ulong modifierFlags,
        double timestamp,
        nint windowNumber,
        nint context,
        short subtype,
        nint data1,
        nint data2);

    [LibraryImport(CoreFoundation, EntryPoint = "CFStringGetCString")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static unsafe partial bool CFStringGetCString(nint theString, byte* buffer, nint bufferSize, uint encoding);

    // NX_SYSDEFINED event type constant (NSSystemDefined, subtype 8 = media key)
    internal const int KNXSysDefined = 14;

    // NX_KEYTYPE_* constants (from IOKit/hidsystem/ev_keymap.h)
    internal const uint NXKeytypeSoundUp = 0;
    internal const uint NXKeytypeSoundDown = 1;
    internal const uint NXKeytypeBrightnessUp = 2;
    internal const uint NXKeytypeBrightnessDown = 3;
    internal const uint NXKeytypeMute = 7;
    internal const uint NXKeytypeEject = 14;
    internal const uint NXKeytypePlay = 16;
    internal const uint NXKeytypeNext = 17;
    internal const uint NXKeytypePrevious = 18;
    internal const uint NXKeytypeFast = 19;
    internal const uint NXKeytypeRewind = 20;

    // -- IOKit: HID system event injection (deskflow/barrier approach) --
    // IOHIDPostEvent posts events at the IOKit HID driver level, below CoreGraphics.
    // This updates the system-wide modifier state read by [NSEvent modifierFlags] class method,
    // which CGEventPost alone does not do. Deprecated since macOS 11 but still functional.

    internal const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";

    // NX event types (IOLLEvent.h) — same numeric values as the CG equivalents
    internal const uint NxKeyDown = 10;
    internal const uint NxKeyUp = 11;
    internal const uint NxFlagsChanged = 12;

    // kNXEventDataVersion (IOLLEvent.h)
    internal const uint KNxEventDataVersion = 2;

    // kIOHIDParamConnectType (IOHIDShared.h) — connection type for IOServiceOpen
    internal const uint KIoHidParamConnectType = 1;

    // device-dependent modifier masks (IOLLEvent.h) — combined with generic CGEventFlag masks
    internal const uint NxDeviceLCmdKeyMask = 0x00000008;
    internal const uint NxDeviceRCmdKeyMask = 0x00000010;
    internal const uint NxDeviceLShiftKeyMask = 0x00000002;
    internal const uint NxDeviceRShiftKeyMask = 0x00000004;
    internal const uint NxDeviceLCtlKeyMask = 0x00000001;
    internal const uint NxDeviceRCtlKeyMask = 0x00002000;
    internal const uint NxDeviceLAltKeyMask = 0x00000020;
    internal const uint NxDeviceRAltKeyMask = 0x00000040;

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOMasterPort(uint bootstrapPort, out uint masterPort);

    [LibraryImport(IOKit, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint IOServiceMatching(string name);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOServiceGetMatchingServices(uint masterPort, nint matching, out uint iterator);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint IOIteratorNext(uint iterator);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOServiceOpen(uint service, uint owningTask, uint type, out uint connect);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOServiceClose(uint connect);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOObjectRelease(uint obj);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOHIDPostEvent(uint connect, uint eventType, IOGPoint location, in NXEventData eventData, uint eventDataVersion,
        uint eventFlags, uint options);

    // -- IOKit: IORegistry (screen lock detection) --

    // kIOMasterPortDefault = 0 (MACH_PORT_NULL); kIOMainPortDefault on macOS 12+, same value
    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint IORegistryGetRootEntry(uint masterPort);

    // returns CFTypeRef (caller owns; must CFRelease); returns 0 on failure
    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint IORegistryEntryCreateCFProperty(uint entry, nint key, nint allocator, uint options);

    internal const uint KIOPMUserActiveLocal = 0;

    // IOKit common power messages: err_system(0x38) | message.
    internal const uint KIOMessageCanSystemSleep = 0xe0000270;
    internal const uint KIOMessageSystemWillSleep = 0xe0000280;
    internal const uint KIOMessageSystemWillPowerOn = 0xe0000320;
    internal const uint KIOMessageSystemHasPoweredOn = 0xe0000300;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void IOServiceInterestCallback(nint refcon, uint service, uint messageType, nint messageArgument);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint IORegisterForSystemPower(
        nint refcon,
        out nint notificationPort,
        IOServiceInterestCallback callback,
        out uint notifier);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IODeregisterForSystemPower(ref uint notifier);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint IONotificationPortGetRunLoopSource(nint notificationPort);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void IONotificationPortDestroy(nint notificationPort);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOAllowPowerChange(uint kernelPort, nint notificationId);

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int IOPMAssertionDeclareUserActivity(nint assertionName, uint userType, out uint assertionId);

    // -- IOKit: power sources (AC/battery state) --

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint IOPSCopyPowerSourcesInfo();

    [LibraryImport(IOKit)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint IOPSGetProvidingPowerSourceType(nint snapshot);

    // -- SystemConfiguration: dynamic store (SSID detection without Location Services) --

    private const string SystemConfiguration = "/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration";

    [LibraryImport(SystemConfiguration)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint SCDynamicStoreCreate(nint allocator, nint name, nint callout, nint context);

    [LibraryImport(SystemConfiguration)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint SCDynamicStoreCopyValue(nint store, nint key);

    // -- SystemConfiguration: network interfaces --

    // a CFArray of SCNetworkInterface the caller releases
    [LibraryImport(SystemConfiguration)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint SCNetworkInterfaceCopyAll();

    [LibraryImport(SystemConfiguration)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint SCNetworkInterfaceGetBSDName(nint networkInterface);

    [LibraryImport(SystemConfiguration)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint SCNetworkInterfaceGetInterfaceType(nint networkInterface);

    // kSCNetworkInterfaceTypeEthernet's value
    internal const string kSCNetworkInterfaceTypeEthernet = "Ethernet";

    // -- CoreFoundation: array --

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFArrayGetCount(nint theArray);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFArrayGetValueAtIndex(nint theArray, nint idx);

    // -- CoreFoundation: boolean --

    // returns unsigned char (Boolean); use != 0 to get a managed bool
    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte CFBooleanGetValue(nint boolean);

    // -- CoreFoundation: dictionary --

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFDictionaryGetValue(nint dict, nint key);

    // -- CoreFoundation: data (length) --

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFDataGetLength(nint theData);

    // -- CoreFoundation: distributed notification center --

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint CFNotificationCenterGetDistributedCenter();

    // suspensionBehavior: CFNotificationSuspensionBehaviorDeliverImmediately = 4
    internal const int CFNotificationSuspensionBehaviorDeliverImmediately = 4;

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFNotificationCenterAddObserver(
        nint center, nint observer, CFNotificationCallback callBack,
        nint name, nint obj, int suspensionBehavior);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFNotificationCenterRemoveObserver(nint center, nint observer, nint name, nint obj);

    [LibraryImport(CoreFoundation)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void CFNotificationCenterPostNotification(
        nint center, nint name, nint obj, nint userInfo, byte deliverImmediately);

    // -- CoreAudio: output volume and mute --

    private const string CoreAudio = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";

    internal const uint KAudioObjectSystemObject = 1;
    internal const uint KAudioHardwarePropertyDefaultOutputDevice = 0x644F7574; // 'dOut'
    internal const uint KAudioObjectPropertyScopeGlobal = 0x676C6F62; // 'glob'
    internal const uint KAudioObjectPropertyScopeOutput = 0x6F757470; // 'outp'
    internal const uint KAudioObjectPropertyElementMain = 0;
    internal const uint KAudioHardwareServiceDevicePropertyVirtualMainVolume = 0x766D7663; // 'vmvc'
    internal const uint KAudioDevicePropertyMute = 0x6D757465; // 'mute'

    [LibraryImport(CoreAudio)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AudioObjectGetPropertyData(
        uint objectId, in AudioObjectPropertyAddress address, uint qualifierDataSize, nint qualifierData,
        ref uint dataSize, out float data);

    [LibraryImport(CoreAudio)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AudioObjectGetPropertyData(
        uint objectId, in AudioObjectPropertyAddress address, uint qualifierDataSize, nint qualifierData,
        ref uint dataSize, out uint data);

    [LibraryImport(CoreAudio)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AudioObjectSetPropertyData(
        uint objectId, in AudioObjectPropertyAddress address, uint qualifierDataSize, nint qualifierData,
        uint dataSize, in float data);

    [LibraryImport(CoreAudio)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int AudioObjectSetPropertyData(
        uint objectId, in AudioObjectPropertyAddress address, uint qualifierDataSize, nint qualifierData,
        uint dataSize, in uint data);

}

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate nint CGEventTapCallBack(nint proxy, int type, nint eventRef, nint userInfo);

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void CFNotificationCallback(nint center, nint observer, nint name, nint obj, nint userInfo);

[StructLayout(LayoutKind.Sequential)]
internal struct CGPoint
{
    internal double X;
    internal double Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct AudioObjectPropertyAddress(uint selector, uint scope, uint element)
{
    internal uint Selector = selector;
    internal uint Scope = scope;
    internal uint Element = element;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CGRect
{
    internal CGPoint Origin;
    internal CGPoint Size;
}

// IOGPoint: cursor location passed to IOHIDPostEvent — verified sizeof=4 via SDK header
[StructLayout(LayoutKind.Sequential)]
internal struct IOGPoint
{
    internal short X;
    internal short Y;
}

// NXEventData: union from IOLLEvent.h — verified sizeof=48, key.repeat at offset 2, keyCode at offset 8 via SDK header
[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct NXEventData
{
    [FieldOffset(2)]
    internal short Repeat;
    [FieldOffset(8)]
    internal ushort KeyCode;
}
