namespace Yreader.App.Views;

public partial class GuideView : System.Windows.Controls.UserControl
{
    public GuideView()
    {
        InitializeComponent();
        SectionNavigator.Attach(GuideScroll, GuideTitle, GuideLinks,
            index => GuideSections.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement);
    }
}
