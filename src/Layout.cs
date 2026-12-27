using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MusePaper
{
    internal enum Framing
    {
        Auto,
        Fit,
        Cover,
        Soft
    }

    internal sealed class LayoutOptions
    {
        internal Framing Mode;
        internal double X = -1, Y = -1;
        internal double Zoom = 1;
        internal LayoutOptions Copy()
        {
            return (LayoutOptions)MemberwiseClone();
        }

        internal void Reset()
        {
            X = Y = -1;
            Zoom = 1;
        }

        static double Ease(double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return t * t * (3 - 2 * t);
        }

        static double Clamp(double value, double low, double high)
        {
            return Math.Min(high, Math.Max(low, value));
        }

        static double Portrait(double aspect)
        {
            return Ease((1.04 - aspect) / .32);
        }

        // As the viewport widens, leave more room below the subject for the foreground.
        static double Line(double aspect, double sourceAspect)
        {
            double line = Clamp(.407 - .163 * aspect, .109, .35);
            return .50 + Portrait(sourceAspect) * (line - .50);
        }

        internal Point Focus(double aspect)
        {
            return new Point(X < 0 ? 0.5 : X, Y < 0 ? 0.5 - 0.114 * Portrait(aspect) : Y);
        }

        internal Rect Frame(double w, double h, double sw, double sh)
        {
            if (w <= 0 || h <= 0 || sw <= 0 || sh <= 0)
                return new Rect();
            bool fill = Mode == Framing.Auto || Mode == Framing.Cover;
            double scale = fill ? Math.Max(w / sw, h / sh) : Math.Min(w / sw, h / sh);
            if (Mode == Framing.Auto)
                scale *= Clamp(Zoom, 1, 1.8);
            double width = sw * scale, height = sh * scale;
            if (Mode == Framing.Auto)
            {
                width = Math.Max(w, width);
                height = Math.Max(h, height);
                var focus = Focus(sw / sh);
                double left = Clamp(.5 * w - focus.X * width, w - width, 0);
                double top = Clamp(Line(w / h, sw / sh) * h - focus.Y * height, h - height, 0);
                return new Rect(left, top, width, height);
            }

            double u = X < 0 ? .5 : X, v = Y < 0 ? .5 : Y;
            if (Mode == Framing.Soft && X < 0 && width < w)
                u += .48 * Ease((w / h - 1.13) / .57) * Ease((.72 - width / w) / .33);
            return new Rect((w - width) * u, (h - height) * v, width, height);
        }

        internal bool Pan(double dx, double dy, Rect frame, double w, double h)
        {
            if (w <= 0 || h <= 0 || frame.Width <= 0 || frame.Height <= 0)
                return false;
            double dw = w - frame.Width, dh = h - frame.Height;
            bool ok = false;
            if (Mode == Framing.Auto)
            {
                if (dw < -.01 && dx != 0)
                {
                    X = (w * .5 - Clamp(frame.Left + dx, dw, 0)) / frame.Width;
                    ok = true;
                }

                if (dh < -.01 && dy != 0)
                {
                    Y = (Line(w / h, frame.Width / frame.Height) * h - Clamp(frame.Top + dy, dh, 0)) / frame.Height;
                    ok = true;
                }

                return ok;
            }

            if (Math.Abs(dw) > 1 && dx != 0)
            {
                X = Clamp((frame.Left + dx) / dw, 0, 1);
                ok = true;
            }

            if (Math.Abs(dh) > 1 && dy != 0)
            {
                Y = Clamp((frame.Top + dy) / dh, 0, 1);
                ok = true;
            }

            return ok;
        }
    }

    // The preview and live window use the exact same layout, independent of image DPI.
    internal sealed class PaperView : System.Windows.Controls.Panel
    {
        readonly Image wash = new Image
        {
            Stretch = Stretch.Fill,
            Opacity = .42,
            IsHitTestVisible = false
        };
        readonly Image photo = new Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false
        };
        internal readonly MediaElement Movie;
        FrameworkElement media;
        LayoutOptions options = new LayoutOptions();
        internal Rect Frame;
        internal double SourceW, SourceH;
        static readonly Brush featherX = Feather(true), featherY = Feather(false);
        static Brush Feather(bool horizontal)
        {
            var b = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(horizontal ? 1 : 0, horizontal ? 0 : 1)
            };
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            b.GradientStops.Add(new GradientStop(Colors.Black, .085));
            b.GradientStops.Add(new GradientStop(Colors.Black, .915));
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            b.Freeze();
            return b;
        }

        internal PaperView(bool withMovie)
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
            UseLayoutRounding = false;
            Children.Add(wash);
            Children.Add(photo);
            media = photo;
            RenderOptions.SetBitmapScalingMode(wash, BitmapScalingMode.Linear);
            RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
            if (withMovie)
            {
                Movie = new MediaElement
                {
                    LoadedBehavior = MediaState.Manual,
                    UnloadedBehavior = MediaState.Manual,
                    Stretch = Stretch.Fill,
                    Volume = 0,
                    IsMuted = true,
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed
                };
                Children.Add(Movie);
                Movie.MediaOpened += delegate
                {
                    Dimensions(Movie.NaturalVideoWidth, Movie.NaturalVideoHeight);
                };
            }
        }

        internal void Dimensions(double x, double y)
        {
            SourceW = x;
            SourceH = y;
            InvalidateMeasure();
        }

        internal void SetImage(BitmapSource bitmap)
        {
            media = photo;
            photo.Visibility = Visibility.Visible;
            photo.Source = bitmap;
            if (Movie != null)
                Movie.Visibility = Visibility.Collapsed;
            wash.Source = null;
            if (bitmap == null)
            {
                Dimensions(0, 0);
                return;
            }

            Dimensions(bitmap.PixelWidth, bitmap.PixelHeight);
            // A small in-memory color wash avoids re-blurring a full monitor on each resize.
            try
            {
                double f = Math.Min(1, 18.0 / Math.Max(SourceW, SourceH));
                var tint = new TransformedBitmap(bitmap, new ScaleTransform(Math.Max(f, 1 / SourceW), Math.Max(f, 1 / SourceH)));
                tint.Freeze();
                wash.Source = tint;
            }
            catch
            {
                wash.Source = null;
            }
        }

        internal void SetVideo(string file)
        {
            SetImage(null);
            photo.Visibility = Visibility.Collapsed;
            media = Movie;
            Movie.Visibility = Visibility.Visible;
            Movie.Source = new Uri(file);
            Movie.Play();
        }

        internal void Configure(LayoutOptions opt)
        {
            options = opt;
            InvalidateArrange();
        }

        protected override Size MeasureOverride(Size size)
        {
            foreach (UIElement child in Children)
                child.Measure(new Size(0, 0));
            return new Size(0, 0);
        }

        protected override Size ArrangeOverride(Size size)
        {
            var w = size.Width;
            var h = size.Height;
            if (w <= 0 || h <= 0 || SourceW <= 0 || SourceH <= 0)
            {
                Frame = new Rect();
                foreach (UIElement c in Children)
                    c.Arrange(Frame);
                return size;
            }

            Frame = options.Frame(w, h, SourceW, SourceH);
            double dw = w - Frame.Width, dh = h - Frame.Height;
            bool soft = options.Mode == Framing.Soft && wash.Source != null && (dw > 2 || dh > 2);
            if (soft)
            {
                // The low-frequency tint fills the unused space. Never stretch the actual picture.
                double s = Math.Max(w / SourceW, h / SourceH);
                double bw = SourceW * s, bh = SourceH * s;
                wash.Arrange(new Rect((w - bw) * .5, (h - bh) * .5, bw, bh));
            }
            else
                wash.Arrange(new Rect(0, 0, 0, 0));
            media.OpacityMask = soft ? (dw > 2 ? featherX : featherY) : null;
            media.Arrange(Frame);
            return size;
        }
    }
}
