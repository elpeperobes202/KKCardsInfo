using KKCardsInfo.Core.Mods;
using Microsoft.VisualBasic.FileIO;

namespace KKCardsInfo.Wpf.Services;

public sealed class RecycleBinFileRemover : IModFileRemover
{
    public void Remove(string filePath)
    {
        FileSystem.DeleteFile(filePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
