using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public sealed partial class TweenRunner
    {
        internal TweenHandle StartBoundFloat(
            object target,
            float endValue,
            float duration,
            TargetBindingKind bindingKind,
            TweenProperty property,
            int auxInt = 0
        )
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _floatStorage.Allocate(out var version);
            ref var entry = ref _floatStorage.GetRef(index);
            entry.EndValue = endValue;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = bindingKind;
            entry.Common.Target = target;
            entry.Common.TargetKey = TargetKey.FromObject(target);
            entry.Common.Property = property;
            entry.Common.AuxInt = auxInt;
            entry.Common.LinkedUnityObject = target as UnityEngine.Object;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Float, _runnerId);
        }

        internal TweenHandle StartBoundVector2(
            object target,
            Vector2 endValue,
            float duration,
            TargetBindingKind bindingKind,
            TweenProperty property,
            int auxInt = 0
        )
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _vector2Storage.Allocate(out var version);
            ref var entry = ref _vector2Storage.GetRef(index);
            entry.EndValue = endValue;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = bindingKind;
            entry.Common.Target = target;
            entry.Common.TargetKey = TargetKey.FromObject(target);
            entry.Common.Property = property;
            entry.Common.AuxInt = auxInt;
            entry.Common.LinkedUnityObject = target as UnityEngine.Object;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Vector2, _runnerId);
        }

        internal TweenHandle StartBoundVector3(
            object target,
            Vector3 endValue,
            float duration,
            TargetBindingKind bindingKind,
            TweenProperty property,
            int auxInt = 0
        )
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _vector3Storage.Allocate(out var version);
            ref var entry = ref _vector3Storage.GetRef(index);
            entry.EndValue = endValue;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = bindingKind;
            entry.Common.Target = target;
            entry.Common.TargetKey = TargetKey.FromObject(target);
            entry.Common.Property = property;
            entry.Common.AuxInt = auxInt;
            entry.Common.LinkedUnityObject = target as UnityEngine.Object;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Vector3, _runnerId);
        }

        internal TweenHandle StartBoundVector4(
            object target,
            Vector4 endValue,
            float duration,
            TargetBindingKind bindingKind,
            TweenProperty property,
            int auxInt = 0
        )
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _vector4Storage.Allocate(out var version);
            ref var entry = ref _vector4Storage.GetRef(index);
            entry.EndValue = endValue;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = bindingKind;
            entry.Common.Target = target;
            entry.Common.TargetKey = TargetKey.FromObject(target);
            entry.Common.Property = property;
            entry.Common.AuxInt = auxInt;
            entry.Common.LinkedUnityObject = target as UnityEngine.Object;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Vector4, _runnerId);
        }

        internal TweenHandle StartBoundQuaternion(
            object target,
            Quaternion endValue,
            float duration,
            TargetBindingKind bindingKind,
            TweenProperty property
        )
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _quaternionStorage.Allocate(out var version);
            ref var entry = ref _quaternionStorage.GetRef(index);
            entry.EndValue = endValue;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = bindingKind;
            entry.Common.Target = target;
            entry.Common.TargetKey = TargetKey.FromObject(target);
            entry.Common.Property = property;
            entry.Common.LinkedUnityObject = target as UnityEngine.Object;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Quaternion, _runnerId);
        }

        internal TweenHandle StartBoundColor(
            object target,
            Color endValue,
            float duration,
            TargetBindingKind bindingKind,
            TweenProperty property,
            int auxInt = 0
        )
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _colorStorage.Allocate(out var version);
            ref var entry = ref _colorStorage.GetRef(index);
            entry.EndValue = endValue;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = bindingKind;
            entry.Common.Target = target;
            entry.Common.TargetKey = TargetKey.FromObject(target);
            entry.Common.Property = property;
            entry.Common.AuxInt = auxInt;
            entry.Common.LinkedUnityObject = target as UnityEngine.Object;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Color, _runnerId);
        }
    }

    internal static class TweenUnityBindings
    {
        public static void InitializeDetachTracking(ref TweenCommonData common)
        {
            if (common.Target is VisualElement ve)
            {
                common.WasAttachedToPanel = ve.panel is not null;
            }
        }

        public static bool IsVisualElementDetached(ref TweenCommonData common)
        {
            if (common.Target is not VisualElement ve)
            {
                return false;
            }

            var isAttached = ve.panel is not null;
            if (isAttached)
            {
                common.WasAttachedToPanel = true;
                return false;
            }

            return common.WasAttachedToPanel;
        }

        public static float ReadFloat(in TweenCommonData common)
        {
            return common.BindingKind switch
            {
                TargetBindingKind.TransformLocalPositionX => ((Transform)common.Target!).localPosition.x,
                TargetBindingKind.TransformLocalPositionY => ((Transform)common.Target!).localPosition.y,
                TargetBindingKind.TransformLocalPositionZ => ((Transform)common.Target!).localPosition.z,
                TargetBindingKind.TransformPositionX => ((Transform)common.Target!).position.x,
                TargetBindingKind.TransformPositionY => ((Transform)common.Target!).position.y,
                TargetBindingKind.TransformPositionZ => ((Transform)common.Target!).position.z,
                TargetBindingKind.TransformLocalScaleX => ((Transform)common.Target!).localScale.x,
                TargetBindingKind.TransformLocalScaleY => ((Transform)common.Target!).localScale.y,
                TargetBindingKind.TransformLocalScaleZ => ((Transform)common.Target!).localScale.z,
                TargetBindingKind.RectTransformAnchoredPositionX => ((RectTransform)common.Target!).anchoredPosition.x,
                TargetBindingKind.RectTransformAnchoredPositionY => ((RectTransform)common.Target!).anchoredPosition.y,
                TargetBindingKind.CanvasGroupAlpha => ((CanvasGroup)common.Target!).alpha,
                TargetBindingKind.MaterialFloat => ((Material)common.Target!).GetFloat(common.AuxInt),
                TargetBindingKind.SpriteRendererAlpha => ((SpriteRenderer)common.Target!).color.a,
                TargetBindingKind.CameraFieldOfView => ((Camera)common.Target!).fieldOfView,
                TargetBindingKind.CameraOrthographicSize => ((Camera)common.Target!).orthographicSize,
                TargetBindingKind.LightIntensity => ((Light)common.Target!).intensity,
                TargetBindingKind.AudioSourceVolume => ((AudioSource)common.Target!).volume,
                TargetBindingKind.AudioSourcePitch => ((AudioSource)common.Target!).pitch,
                TargetBindingKind.VisualElementOpacity => ((VisualElement)common.Target!).resolvedStyle.opacity,
                TargetBindingKind.VisualElementTranslateX => ((VisualElement)common.Target!).resolvedStyle.translate.x,
                TargetBindingKind.VisualElementTranslateY => ((VisualElement)common.Target!).resolvedStyle.translate.y,
                TargetBindingKind.VisualElementRotateDeg => (
                    (VisualElement)common.Target!
                ).resolvedStyle.rotate.angle.ToDegrees(),
                TargetBindingKind.VisualElementScaleX => ReadScaleAxis((VisualElement)common.Target!, isX: true),
                TargetBindingKind.VisualElementScaleY => ReadScaleAxis((VisualElement)common.Target!, isX: false),
                TargetBindingKind.VisualElementWidth => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.width,
                    ((VisualElement)common.Target!).resolvedStyle.width
                ),
                TargetBindingKind.VisualElementHeight => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.height,
                    ((VisualElement)common.Target!).resolvedStyle.height
                ),
                TargetBindingKind.VisualElementLeft => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.left,
                    ((VisualElement)common.Target!).resolvedStyle.left
                ),
                TargetBindingKind.VisualElementTop => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.top,
                    ((VisualElement)common.Target!).resolvedStyle.top
                ),
                TargetBindingKind.VisualElementRight => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.right,
                    ((VisualElement)common.Target!).resolvedStyle.right
                ),
                TargetBindingKind.VisualElementBottom => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.bottom,
                    ((VisualElement)common.Target!).resolvedStyle.bottom
                ),
                TargetBindingKind.VisualElementMarginTop => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.marginTop,
                    ((VisualElement)common.Target!).resolvedStyle.marginTop
                ),
                TargetBindingKind.VisualElementMarginBottom => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.marginBottom,
                    ((VisualElement)common.Target!).resolvedStyle.marginBottom
                ),
                TargetBindingKind.VisualElementMarginLeft => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.marginLeft,
                    ((VisualElement)common.Target!).resolvedStyle.marginLeft
                ),
                TargetBindingKind.VisualElementMarginRight => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.marginRight,
                    ((VisualElement)common.Target!).resolvedStyle.marginRight
                ),
                TargetBindingKind.VisualElementPaddingTop => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.paddingTop,
                    ((VisualElement)common.Target!).resolvedStyle.paddingTop
                ),
                TargetBindingKind.VisualElementPaddingBottom => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.paddingBottom,
                    ((VisualElement)common.Target!).resolvedStyle.paddingBottom
                ),
                TargetBindingKind.VisualElementPaddingLeft => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.paddingLeft,
                    ((VisualElement)common.Target!).resolvedStyle.paddingLeft
                ),
                TargetBindingKind.VisualElementPaddingRight => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.paddingRight,
                    ((VisualElement)common.Target!).resolvedStyle.paddingRight
                ),
                TargetBindingKind.VisualElementBorderRadius => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.borderTopLeftRadius,
                    ((VisualElement)common.Target!).resolvedStyle.borderTopLeftRadius
                ),
                TargetBindingKind.VisualElementBorderWidth => ReadStyleFloat(
                    ((VisualElement)common.Target!).style.borderTopWidth,
                    ((VisualElement)common.Target!).resolvedStyle.borderTopWidth
                ),
                TargetBindingKind.VisualElementFontSize => ReadStyleLengthPx(
                    ((VisualElement)common.Target!).style.fontSize,
                    ((VisualElement)common.Target!).resolvedStyle.fontSize
                ),
                _ => 0f,
            };
        }

        private static float ReadScaleAxis(VisualElement ve, bool isX)
        {
            var inline = ve.style.scale;
            if (inline.keyword == StyleKeyword.Undefined)
            {
                return isX ? inline.value.value.x : inline.value.value.y;
            }

            var resolved = ve.resolvedStyle.scale.value;
            return isX ? resolved.x : resolved.y;
        }

        private static float ReadStyleLengthPx(StyleLength inline, float resolved)
        {
            if (inline.keyword == StyleKeyword.Undefined)
            {
                return inline.value.value;
            }

            return float.IsNaN(resolved) ? 0f : resolved;
        }

        private static float ReadStyleFloat(StyleFloat inline, float resolved)
        {
            if (inline.keyword == StyleKeyword.Undefined)
            {
                return inline.value;
            }

            return float.IsNaN(resolved) ? 0f : resolved;
        }

        public static void ApplyFloat(in TweenCommonData common, float value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.TransformLocalPositionX:
                {
                    var t = (Transform)common.Target!;
                    var p = t.localPosition;
                    p.x = value;
                    t.localPosition = p;
                    break;
                }
                case TargetBindingKind.TransformLocalPositionY:
                {
                    var t = (Transform)common.Target!;
                    var p = t.localPosition;
                    p.y = value;
                    t.localPosition = p;
                    break;
                }
                case TargetBindingKind.TransformLocalPositionZ:
                {
                    var t = (Transform)common.Target!;
                    var p = t.localPosition;
                    p.z = value;
                    t.localPosition = p;
                    break;
                }
                case TargetBindingKind.TransformPositionX:
                {
                    var t = (Transform)common.Target!;
                    var p = t.position;
                    p.x = value;
                    t.position = p;
                    break;
                }
                case TargetBindingKind.TransformPositionY:
                {
                    var t = (Transform)common.Target!;
                    var p = t.position;
                    p.y = value;
                    t.position = p;
                    break;
                }
                case TargetBindingKind.TransformPositionZ:
                {
                    var t = (Transform)common.Target!;
                    var p = t.position;
                    p.z = value;
                    t.position = p;
                    break;
                }
                case TargetBindingKind.TransformLocalScaleX:
                {
                    var t = (Transform)common.Target!;
                    var s = t.localScale;
                    s.x = value;
                    t.localScale = s;
                    break;
                }
                case TargetBindingKind.TransformLocalScaleY:
                {
                    var t = (Transform)common.Target!;
                    var s = t.localScale;
                    s.y = value;
                    t.localScale = s;
                    break;
                }
                case TargetBindingKind.TransformLocalScaleZ:
                {
                    var t = (Transform)common.Target!;
                    var s = t.localScale;
                    s.z = value;
                    t.localScale = s;
                    break;
                }
                case TargetBindingKind.RectTransformAnchoredPositionX:
                {
                    var rt = (RectTransform)common.Target!;
                    var p = rt.anchoredPosition;
                    p.x = value;
                    rt.anchoredPosition = p;
                    break;
                }
                case TargetBindingKind.RectTransformAnchoredPositionY:
                {
                    var rt = (RectTransform)common.Target!;
                    var p = rt.anchoredPosition;
                    p.y = value;
                    rt.anchoredPosition = p;
                    break;
                }
                case TargetBindingKind.CanvasGroupAlpha:
                    ((CanvasGroup)common.Target!).alpha = value;
                    break;
                case TargetBindingKind.MaterialFloat:
                    ((Material)common.Target!).SetFloat(common.AuxInt, value);
                    break;
                case TargetBindingKind.SpriteRendererAlpha:
                {
                    var sr = (SpriteRenderer)common.Target!;
                    var c = sr.color;
                    c.a = value;
                    sr.color = c;
                    break;
                }
                case TargetBindingKind.CameraFieldOfView:
                    ((Camera)common.Target!).fieldOfView = value;
                    break;
                case TargetBindingKind.CameraOrthographicSize:
                    ((Camera)common.Target!).orthographicSize = value;
                    break;
                case TargetBindingKind.LightIntensity:
                    ((Light)common.Target!).intensity = value;
                    break;
                case TargetBindingKind.AudioSourceVolume:
                    ((AudioSource)common.Target!).volume = value;
                    break;
                case TargetBindingKind.AudioSourcePitch:
                    ((AudioSource)common.Target!).pitch = value;
                    break;
                case TargetBindingKind.VisualElementOpacity:
                    ((VisualElement)common.Target!).style.opacity = value;
                    break;
                case TargetBindingKind.VisualElementTranslateX:
                {
                    var ve = (VisualElement)common.Target!;
                    var inline = ve.style.translate;
                    if (inline.keyword == StyleKeyword.Undefined)
                    {
                        var current = inline.value;
                        ve.style.translate = new Translate(Length.Pixels(value), current.y, current.z);
                    }
                    else
                    {
                        var current = ve.resolvedStyle.translate;
                        ve.style.translate = new Translate(Length.Pixels(value), Length.Pixels(current.y), current.z);
                    }

                    break;
                }
                case TargetBindingKind.VisualElementTranslateY:
                {
                    var ve = (VisualElement)common.Target!;
                    var inline = ve.style.translate;
                    if (inline.keyword == StyleKeyword.Undefined)
                    {
                        var current = inline.value;
                        ve.style.translate = new Translate(current.x, Length.Pixels(value), current.z);
                    }
                    else
                    {
                        var current = ve.resolvedStyle.translate;
                        ve.style.translate = new Translate(Length.Pixels(current.x), Length.Pixels(value), current.z);
                    }

                    break;
                }
                case TargetBindingKind.VisualElementRotateDeg:
                    ((VisualElement)common.Target!).style.rotate = new Rotate(Angle.Degrees(value));
                    break;
                case TargetBindingKind.VisualElementScaleX:
                {
                    var ve = (VisualElement)common.Target!;
                    var inline = ve.style.scale;
                    var current =
                        inline.keyword == StyleKeyword.Undefined ? inline.value.value : ve.resolvedStyle.scale.value;
                    ve.style.scale = new Scale(new Vector3(value, current.y, current.z));
                    break;
                }
                case TargetBindingKind.VisualElementScaleY:
                {
                    var ve = (VisualElement)common.Target!;
                    var inline = ve.style.scale;
                    var current =
                        inline.keyword == StyleKeyword.Undefined ? inline.value.value : ve.resolvedStyle.scale.value;
                    ve.style.scale = new Scale(new Vector3(current.x, value, current.z));
                    break;
                }
                case TargetBindingKind.VisualElementWidth:
                    ((VisualElement)common.Target!).style.width = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementHeight:
                    ((VisualElement)common.Target!).style.height = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementLeft:
                    ((VisualElement)common.Target!).style.left = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementTop:
                    ((VisualElement)common.Target!).style.top = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementRight:
                    ((VisualElement)common.Target!).style.right = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementBottom:
                    ((VisualElement)common.Target!).style.bottom = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementMarginTop:
                    ((VisualElement)common.Target!).style.marginTop = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementMarginBottom:
                    ((VisualElement)common.Target!).style.marginBottom = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementMarginLeft:
                    ((VisualElement)common.Target!).style.marginLeft = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementMarginRight:
                    ((VisualElement)common.Target!).style.marginRight = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementPaddingTop:
                    ((VisualElement)common.Target!).style.paddingTop = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementPaddingBottom:
                    ((VisualElement)common.Target!).style.paddingBottom = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementPaddingLeft:
                    ((VisualElement)common.Target!).style.paddingLeft = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementPaddingRight:
                    ((VisualElement)common.Target!).style.paddingRight = Length.Pixels(value);
                    break;
                case TargetBindingKind.VisualElementBorderRadius:
                {
                    var s = ((VisualElement)common.Target!).style;
                    var len = Length.Pixels(value);
                    s.borderTopLeftRadius = len;
                    s.borderTopRightRadius = len;
                    s.borderBottomLeftRadius = len;
                    s.borderBottomRightRadius = len;
                    break;
                }
                case TargetBindingKind.VisualElementBorderWidth:
                {
                    var s = ((VisualElement)common.Target!).style;
                    s.borderTopWidth = value;
                    s.borderBottomWidth = value;
                    s.borderLeftWidth = value;
                    s.borderRightWidth = value;
                    break;
                }
                case TargetBindingKind.VisualElementFontSize:
                    ((VisualElement)common.Target!).style.fontSize = Length.Pixels(value);
                    break;
            }
        }

        public static Vector2 ReadVector2(in TweenCommonData common)
        {
            return common.BindingKind switch
            {
                TargetBindingKind.RectTransformAnchoredPosition => ((RectTransform)common.Target!).anchoredPosition,
                TargetBindingKind.RectTransformSizeDelta => ((RectTransform)common.Target!).sizeDelta,
                TargetBindingKind.VisualElementTranslatePx => (Vector2)
                    ((VisualElement)common.Target!).resolvedStyle.translate,
                TargetBindingKind.VisualElementScale => (Vector2)
                    ((VisualElement)common.Target!).resolvedStyle.scale.value,
                TargetBindingKind.VisualElementSize => new Vector2(
                    ReadStyleLengthPx(
                        ((VisualElement)common.Target!).style.width,
                        ((VisualElement)common.Target!).resolvedStyle.width
                    ),
                    ReadStyleLengthPx(
                        ((VisualElement)common.Target!).style.height,
                        ((VisualElement)common.Target!).resolvedStyle.height
                    )
                ),
                _ => Vector2.zero,
            };
        }

        public static void ApplyVector2(in TweenCommonData common, Vector2 value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.RectTransformAnchoredPosition:
                    ((RectTransform)common.Target!).anchoredPosition = value;
                    break;
                case TargetBindingKind.RectTransformSizeDelta:
                    ((RectTransform)common.Target!).sizeDelta = value;
                    break;
                case TargetBindingKind.VisualElementTranslatePx:
                    ((VisualElement)common.Target!).style.translate = new Translate(
                        Length.Pixels(value.x),
                        Length.Pixels(value.y),
                        0f
                    );
                    break;
                case TargetBindingKind.VisualElementScale:
                    ((VisualElement)common.Target!).style.scale = new Scale(new Vector3(value.x, value.y, 1f));
                    break;
                case TargetBindingKind.VisualElementSize:
                {
                    var s = ((VisualElement)common.Target!).style;
                    s.width = Length.Pixels(value.x);
                    s.height = Length.Pixels(value.y);
                    break;
                }
            }
        }

        public static Vector3 ReadVector3(in TweenCommonData common)
        {
            return common.BindingKind switch
            {
                TargetBindingKind.TransformPosition => ((Transform)common.Target!).position,
                TargetBindingKind.TransformLocalPosition => ((Transform)common.Target!).localPosition,
                TargetBindingKind.TransformLocalEulerAngles => ((Transform)common.Target!).localEulerAngles,
                TargetBindingKind.TransformLocalScale => ((Transform)common.Target!).localScale,
                _ => Vector3.zero,
            };
        }

        public static void ApplyVector3(in TweenCommonData common, Vector3 value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.TransformPosition:
                    ((Transform)common.Target!).position = value;
                    break;
                case TargetBindingKind.TransformLocalPosition:
                    ((Transform)common.Target!).localPosition = value;
                    break;
                case TargetBindingKind.TransformLocalEulerAngles:
                    ((Transform)common.Target!).localEulerAngles = value;
                    break;
                case TargetBindingKind.TransformLocalScale:
                    ((Transform)common.Target!).localScale = value;
                    break;
            }
        }

        public static Vector4 ReadVector4(in TweenCommonData common)
        {
            return common.BindingKind switch
            {
                TargetBindingKind.MaterialVector => ((Material)common.Target!).GetVector(common.AuxInt),
                _ => Vector4.zero,
            };
        }

        public static void ApplyVector4(in TweenCommonData common, Vector4 value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.MaterialVector:
                    ((Material)common.Target!).SetVector(common.AuxInt, value);
                    break;
            }
        }

        public static Quaternion ReadQuaternion(in TweenCommonData common)
        {
            return common.BindingKind switch
            {
                TargetBindingKind.TransformRotation => ((Transform)common.Target!).rotation,
                TargetBindingKind.TransformLocalRotation => ((Transform)common.Target!).localRotation,
                _ => Quaternion.identity,
            };
        }

        public static void ApplyQuaternion(in TweenCommonData common, Quaternion value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.TransformRotation:
                    ((Transform)common.Target!).rotation = value;
                    break;
                case TargetBindingKind.TransformLocalRotation:
                    ((Transform)common.Target!).localRotation = value;
                    break;
            }
        }

        public static Color ReadColor(in TweenCommonData common)
        {
            return common.BindingKind switch
            {
                TargetBindingKind.MaterialColor => ((Material)common.Target!).GetColor(common.AuxInt),
                TargetBindingKind.SpriteRendererColor => ((SpriteRenderer)common.Target!).color,
                TargetBindingKind.CameraBackgroundColor => ((Camera)common.Target!).backgroundColor,
                TargetBindingKind.LightColor => ((Light)common.Target!).color,
                TargetBindingKind.VisualElementColor => ((VisualElement)common.Target!).resolvedStyle.color,
                TargetBindingKind.VisualElementBackgroundColor => ((VisualElement)common.Target!)
                    .resolvedStyle
                    .backgroundColor,
                TargetBindingKind.VisualElementBorderColor => (
                    ((VisualElement)common.Target!).style.borderTopColor.keyword == StyleKeyword.Undefined
                        ? ((VisualElement)common.Target!).style.borderTopColor.value
                        : ((VisualElement)common.Target!).resolvedStyle.borderTopColor
                ),
                _ => Color.white,
            };
        }

        public static void ApplyColor(in TweenCommonData common, Color value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.MaterialColor:
                    ((Material)common.Target!).SetColor(common.AuxInt, value);
                    break;
                case TargetBindingKind.SpriteRendererColor:
                    ((SpriteRenderer)common.Target!).color = value;
                    break;
                case TargetBindingKind.CameraBackgroundColor:
                    ((Camera)common.Target!).backgroundColor = value;
                    break;
                case TargetBindingKind.LightColor:
                    ((Light)common.Target!).color = value;
                    break;
                case TargetBindingKind.VisualElementColor:
                    ((VisualElement)common.Target!).style.color = value;
                    break;
                case TargetBindingKind.VisualElementBackgroundColor:
                    ((VisualElement)common.Target!).style.backgroundColor = value;
                    break;
                case TargetBindingKind.VisualElementBorderColor:
                {
                    var s = ((VisualElement)common.Target!).style;
                    s.borderTopColor = value;
                    s.borderBottomColor = value;
                    s.borderLeftColor = value;
                    s.borderRightColor = value;
                    break;
                }
            }
        }
    }
}
