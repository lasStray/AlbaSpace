using System;
using System.ComponentModel;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Sections;

public partial class CharacterGallerySectionView : UserControl
{
    private MainWindowViewModel? _subscribedVm;
    private CompositionVisual? _characterMarqueeVisual;

    public CharacterGallerySectionView()
    {
        InitializeComponent();

        CharacterMarqueeTrack.AttachedToVisualTree += (_, _) => StartCharacterMarquee();
        CharacterMarqueeTrack.DetachedFromVisualTree += (_, _) => StopCharacterMarquee();
        CharacterMarqueeTrack.SizeChanged += (_, _) => StartCharacterMarquee();
        DataContextChanged += (_, _) => AttachViewModel();
    }

    private void AttachViewModel()
    {
        if (_subscribedVm is not null)
            _subscribedVm.PropertyChanged -= ViewModel_PropertyChanged;

        if (DataContext is MainWindowViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += ViewModel_PropertyChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainWindowViewModel.IsSectionPanelOpen)
            or nameof(MainWindowViewModel.IsSectionCharacters)
            or nameof(MainWindowViewModel.ActiveRailSection)))
            return;

        if (_subscribedVm?.IsSectionPanelOpen == true && _subscribedVm.IsSectionCharacters)
            StartCharacterMarquee();
        else
            StopCharacterMarquee();
    }

    private void StartCharacterMarquee()
    {
        if (_subscribedVm?.IsSectionPanelOpen != true || !_subscribedVm.IsSectionCharacters)
            return;

        var loopWidth = _subscribedVm.CharacterMarqueeLoopWidth;
        if (loopWidth <= CharacterMarqueeViewport.Bounds.Width || loopWidth <= 0)
            return;

        _characterMarqueeVisual ??= ElementComposition.GetElementVisual(CharacterMarqueeTrack);
        if (_characterMarqueeVisual is null)
            return;

        _characterMarqueeVisual.StopAnimation(nameof(CompositionVisual.Offset));
        var animation = _characterMarqueeVisual.Compositor.CreateVector3KeyFrameAnimation();
        animation.Duration = TimeSpan.FromSeconds(loopWidth / 32);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        var startOffset = _characterMarqueeVisual.Offset;
        var startVector = new Vector3((float)startOffset.X, (float)startOffset.Y, (float)startOffset.Z);
        animation.InsertKeyFrame(0f, startVector);
        animation.InsertKeyFrame(1f, new Vector3(startVector.X - (float)loopWidth, startVector.Y, startVector.Z));
        _characterMarqueeVisual.StartAnimation(nameof(CompositionVisual.Offset), animation);
    }

    private void StopCharacterMarquee() =>
        _characterMarqueeVisual?.StopAnimation(nameof(CompositionVisual.Offset));

    private void CharacterGalleryItem_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is Border { DataContext: CharacterGalleryItem item } &&
            DataContext is MainWindowViewModel vm)
        {
            _ = vm.OpenChatFromSidebarCommand.ExecuteAsync(item.LatestChat);
        }
    }

    private void CharacterGalleryAction_PointerPressed(object? sender, PointerPressedEventArgs e) =>
        e.Handled = true;

    private void CharacterGalleryAction_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: "edit-character", DataContext: CharacterGalleryItem editItem } &&
            DataContext is MainWindowViewModel editVm)
        {
            editVm.EditGalleryCharacter(editItem);
        }
        else if (sender is Button { Tag: "main-character", DataContext: CharacterGalleryItem mainItem } &&
                 DataContext is MainWindowViewModel mainVm)
        {
            _ = mainVm.ToggleMainCharacterAsync(mainItem);
        }
        else if (sender is Button { Tag: "delete-character", DataContext: CharacterGalleryItem item } &&
                 DataContext is MainWindowViewModel vm)
        {
            vm.RequestDeleteGalleryCharacter(item);
        }

        e.Handled = true;
    }

    private async void ImportCharacterCard_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickCharacterCardAsync(this);
        if (path is not null)
            await vm.ImportCharacterCardAsync(path);
    }
}
