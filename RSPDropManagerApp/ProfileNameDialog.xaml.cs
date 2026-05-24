using System.Windows;

namespace RSPDropManagerApp
{
    public partial class ProfileNameDialog : Window
    {
        public string? ProfileName => NameBox.Text;

        public ProfileNameDialog()
        {
            InitializeComponent();
            NameBox.Focus();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text))
            {
                MessageBox.Show("フォルダ名を入力してください", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}