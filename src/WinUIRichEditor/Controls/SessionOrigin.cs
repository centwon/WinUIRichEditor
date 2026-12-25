using System;
using System.Numerics;
using Microsoft.Graphics.Canvas;

namespace WinUIRichEditor.Controls;

/// <summary>Where a drawing session's (0, 0) really is on the surface Direct2D draws to. Win2D puts the place of a
/// canvas's region into the device context's transform and leaves it out of <see cref="CanvasDrawingSession.Transform"/>,
/// so it can be read from the device context only.</summary>
internal static unsafe class SessionOrigin
{
    /// <summary>The translation of the device context's transform, in the session's units; null when it cannot be read.</summary>
    internal static Vector2? Read(CanvasDrawingSession ds)
    {
        nint session = 0, wrapper = 0, context = 0;
        try
        {
            session = WinRT.MarshalInspectable<CanvasDrawingSession>.FromManaged(ds);
            if (session == 0) return null;
            Guid wrapperId = new("5F10688D-EA55-4D55-A3B0-4DDB55C0C20A"), contextId = new("E8F7FE7A-191C-466D-AD95-975678BDA998");
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Vtbl(session)[0])(session, &wrapperId, &wrapper) < 0) return null;
            if (((delegate* unmanaged[Stdcall]<nint, nint, float, Guid*, nint*, int>)Vtbl(wrapper)[3])( // ICanvasResourceWrapperNative::GetNativeResource
                    wrapper, 0, 0, &contextId, &context) < 0) return null;
            Matrix3x2 m;
            ((delegate* unmanaged[Stdcall]<nint, Matrix3x2*, void>)Vtbl(context)[31])(context, &m); // ID2D1RenderTarget::GetTransform
            return m.Translation;
        }
        finally { Release(context); Release(wrapper); Release(session); }
    }

    private static nint* Vtbl(nint unknown) => *(nint**)unknown;

    private static void Release(nint unknown)
    {
        if (unknown != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(unknown)[2])(unknown);
    }
}
