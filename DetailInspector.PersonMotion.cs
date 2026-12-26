using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace IWA;

internal sealed partial class DetailInspector
{
    private readonly TranslateTransform _personOffset = new();
    private Storyboard? _personMotion;
    private bool _personMotionWide;
    private bool _closingPerson;
    private bool PersonIsEnemy => _people is { Length: > 0 } && _people[_person].EnemyDetails;
    private double PersonDrawerWidth => PersonIsEnemy ? 340 : DrawerWidth;
    private bool PersonUsesDrawer => ActualWidth >= (PersonIsEnemy ? 900 : WideBreakpoint);

    private void StopPersonMotion()
    {
        var current = _personMotion;
        _personMotion = null;
        current?.Stop();
        _personOffset.X = 0;
        _sheet.Opacity = 1;
        _personScrim.Opacity = 1;
    }

    private void PersonViewportChanged()
    {
        Fit();
        if (_personMotion is null || _personMotionWide == PersonUsesDrawer) return;
        if (_closingPerson) FinishPersonClose(restoreFocus: true);
        else StopPersonMotion();
    }

    private void AnimatePerson(bool opening)
    {
        // Allow a close during the opening transition to reverse from the current render state.
        double x = _personOffset.X, opacity = _sheet.Opacity, shade = _personScrim.Opacity;
        bool interrupted = _personMotion is not null;
        StopPersonMotion();
        if (!CardMotion.Enabled)
        {
            if (!opening) FinishPersonClose(restoreFocus: true);
            return;
        }

        _personMotionWide = PersonUsesDrawer;
        int ms = _personMotionWide ? (opening ? 200 : 165) : (opening ? 150 : 120);
        double distance = PersonDrawerWidth + 1;
        var motion = new Storyboard();
        _personMotion = motion;
        if (_personMotionWide)
            Add(_personOffset, nameof(TranslateTransform.X),
                opening ? distance : interrupted ? x : 0, opening ? 0 : distance, ease: true);
        else
            Add(_sheet, nameof(Opacity), opening ? 0 : interrupted ? opacity : 1, opening ? 1 : 0, ease: false);
        Add(_personScrim, nameof(Opacity), opening ? 0 : interrupted ? shade : 1, opening ? 1 : 0, ease: false);
        motion.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_personMotion, motion)) return;
            if (opening) StopPersonMotion();
            else FinishPersonClose(restoreFocus: true);
        };
        motion.Begin();

        void Add(DependencyObject target, string property, double from, double to, bool ease)
        {
            var animation = new DoubleAnimation
            {
                From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(ms)),
                EasingFunction = ease ? new CubicEase { EasingMode = opening ? EasingMode.EaseOut : EasingMode.EaseIn } : null
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            motion.Children.Add(animation);
        }
    }
}
