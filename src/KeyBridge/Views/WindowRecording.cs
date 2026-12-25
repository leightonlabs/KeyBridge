using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using KeyBridge.Models;
using KeyBridge.Services;

namespace KeyBridge.Views
{
    // A capture belongs to one visible window and can complete only once.
    internal sealed class WindowRecording
    {
        private readonly Window _owner;
        private readonly KeyboardHookEngine _engine;
        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        private Action _onStopped;
        private int _generation;

        internal WindowRecording(Window owner, KeyboardHookEngine engine)
        {
            _owner = owner;
            _engine = engine;
            _timer.Tick += (s, e) => Stop();
            owner.Deactivated += (s, e) => Stop();
            owner.StateChanged += (s, e) => { if (owner.WindowState == WindowState.Minimized) Stop(); };
            owner.IsVisibleChanged += (s, e) => { if (!owner.IsVisible) Stop(); };
            owner.Closing += (s, e) => Stop();
        }

        internal bool Active => _onStopped != null;

        internal void Start(Action<KeyCombo> captured, Action stopped)
        {
            Stop();
            if (!_engine.IsHookInstalled)
            {
                stopped();
                MessageBox.Show(_owner, "键盘监听尚未启动。请在主界面重新打开映射开关后重试。", "KeyBridge",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var handle = new WindowInteropHelper(_owner).Handle;
            if (handle == IntPtr.Zero || !_owner.IsActive || !_owner.IsVisible)
            {
                stopped();
                return;
            }

            _onStopped = stopped;
            int generation = ++_generation;
            _engine.StartRecording(handle, key => _owner.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (generation != _generation || !Active) return;
                Stop();
                if (key?.IsValid == true && _owner.IsActive && _owner.IsVisible &&
                    _owner.WindowState != WindowState.Minimized)
                    captured(key);
            })));
            _timer.Start();
        }

        internal void Stop()
        {
            if (!Active) return;
            _generation++;
            _timer.Stop();
            _engine.StopRecording();
            var callback = _onStopped;
            _onStopped = null;
            callback();
        }
    }
}
