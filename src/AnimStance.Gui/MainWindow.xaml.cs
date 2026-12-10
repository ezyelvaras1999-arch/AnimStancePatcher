using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using AnimStance.Core;
using Microsoft.Win32;

namespace AnimStance.Gui;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void BrowseInput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Selecionar ficheiro OAR ou DAR",
            Filter = "Ficheiros OAR / DAR (*.json;*.txt)|*.json;*.txt|Todos os ficheiros (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            InputPathBox.Text = dialog.FileName;
            if (string.IsNullOrWhiteSpace(OutputPathBox.Text))
            {
                OutputPathBox.Text = dialog.FileName;
            }

            string fileName = Path.GetFileName(dialog.FileName);
            if (fileName.Equals("_conditions.txt", StringComparison.OrdinalIgnoreCase))
            {
                TypeComboBox.SelectedIndex = 1; // DAR
            }
            else if (fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                TypeComboBox.SelectedIndex = 0; // OAR
            }

            try
            {
                var (text, _) = ReadFileWithBomInfo(dialog.FileName);
                PreviewBox.Text = text;
                StatusText.Text = $"Carregado: {fileName}";
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Erro ao ler ficheiro: {ex.Message}";
            }
        }
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Guardar ficheiro resultante",
            FileName = string.IsNullOrWhiteSpace(OutputPathBox.Text)
                ? Path.GetFileName(InputPathBox.Text)
                : Path.GetFileName(OutputPathBox.Text),
            Filter = "Ficheiros OAR / DAR (*.json;*.txt)|*.json;*.txt|Todos os ficheiros (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            OutputPathBox.Text = dialog.FileName;
        }
    }

    private void RemoveCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        EffectBox.IsEnabled = RemoveCheckBox.IsChecked != true;
    }

    private void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (!TryComputePatch(out _, out string resultText, out string note))
            return;

        PreviewBox.Text = resultText;
        StatusText.Text = string.IsNullOrWhiteSpace(note)
            ? "Pré-visualização atualizada."
            : $"Pré-visualização atualizada ({note}).";
    }

    private void ApplyAndSave_Click(object sender, RoutedEventArgs e)
    {
        string outPath = OutputPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outPath))
        {
            MessageBox.Show(this, "Indica o caminho do ficheiro de saída.", "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!TryComputePatch(out bool hasUtf8Bom, out string resultText, out string note))
            return;

        try
        {
            string? outDir = Path.GetDirectoryName(Path.GetFullPath(outPath));
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            WriteFileWithBomInfo(outPath, resultText, hasUtf8Bom);
            PreviewBox.Text = resultText;
            StatusText.Text = string.IsNullOrWhiteSpace(note)
                ? $"Guardado com sucesso em: {outPath}"
                : $"Guardado ({note}) em: {outPath}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Falha ao gravar ficheiro:\n{ex.Message}", "Erro",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool TryComputePatch(out bool hasUtf8Bom, out string resultText, out string note)
    {
        hasUtf8Bom = false;
        resultText = string.Empty;
        note = string.Empty;

        string inPath = InputPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(inPath) || !File.Exists(inPath))
        {
            MessageBox.Show(this, "Seleciona um ficheiro de entrada válido.", "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        string plugin = PluginBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(plugin))
        {
            MessageBox.Show(this, "Indica o nome do plugin (ex.: AnimStanceLE.esp).", "AnimStance Patcher",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        bool remove = RemoveCheckBox.IsChecked == true;
        uint effectLocal = 0;

        if (!remove)
        {
            string effectStr = EffectBox.Text.Trim();
            if (!SlotPool.TryParseHexOrDec(effectStr, out effectLocal))
            {
                MessageBox.Show(this, $"FormID de efeito inválido: {effectStr}", "AnimStance Patcher",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        string kind = ((TypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "OAR").ToUpperInvariant();
        string raw;

        try
        {
            (raw, hasUtf8Bom) = ReadFileWithBomInfo(inPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Erro ao ler o ficheiro de entrada:\n{ex.Message}", "Erro",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        PatchResult patch = kind switch
        {
            "DAR" => remove
                ? TextPatcher.DarRemoveSelector(raw, plugin)
                : TextPatcher.DarAddSelector(raw, plugin, effectLocal),
            _ => remove
                ? TextPatcher.OarRemoveSelector(raw, plugin)
                : TextPatcher.OarAddSelector(raw, plugin, effectLocal)
        };

        if (!patch.Ok)
        {
            MessageBox.Show(this, $"Operação recusada:\n{patch.Note}", "Recusado",
                MessageBoxButton.OK, MessageBoxImage.Information);
            StatusText.Text = $"Recusado: {patch.Note}";
            return false;
        }

        resultText = patch.Text;
        note = patch.Note;
        return true;
    }

    private static (string Text, bool HasUtf8Bom) ReadFileWithBomInfo(string path)
    {
        byte[] rawBytes = File.ReadAllBytes(path);
        bool hasBom = rawBytes.Length >= 3 &&
                      rawBytes[0] == 0xEF &&
                      rawBytes[1] == 0xBB &&
                      rawBytes[2] == 0xBF;

        string text = hasBom
            ? Encoding.UTF8.GetString(rawBytes, 3, rawBytes.Length - 3)
            : Encoding.UTF8.GetString(rawBytes);

        return (text, hasBom);
    }

    private static void WriteFileWithBomInfo(string path, string text, bool hasUtf8Bom)
    {
        string fullPath = Path.GetFullPath(path);
        string tmpPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] bodyBytes = Encoding.UTF8.GetBytes(text);

        if (hasUtf8Bom)
        {
            var outBytes = new byte[3 + bodyBytes.Length];
            outBytes[0] = 0xEF;
            outBytes[1] = 0xBB;
            outBytes[2] = 0xBF;
            Buffer.BlockCopy(bodyBytes, 0, outBytes, 3, bodyBytes.Length);
            File.WriteAllBytes(tmpPath, outBytes);
        }
        else
        {
            File.WriteAllBytes(tmpPath, bodyBytes);
        }

        File.Move(tmpPath, fullPath, overwrite: true);
    }
}
