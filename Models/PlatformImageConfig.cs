using System.Collections.Generic;

namespace QuickPlayCSharp
{
    // 單一圖檔類型的詳細設定
    public class ImageTypeDetail
    {
        public string TypeName { get; set; } = string.Empty; // 例如 Boxart, Title 等
        public int ReadSourceType { get; set; } = 0;          // 0 = 資料夾, 1 = ZIP
        public string FolderPath { get; set; } = string.Empty;
        public string ZipPath { get; set; } = string.Empty;
    }

    // 平台圖檔設定資料模型
    public class PlatformImageConfig
    {
        public string PlatformName { get; set; } = string.Empty;

        // ROM Scan 新增遊戲時套用的平台預設媒體種類；既有遊戲不因平台設定變更而覆蓋。
        public string DefaultGameMediaType { get; set; } = "Default";

        // 舊的清單相容保留，或者改用明細對應
        public List<string> ImageTypes { get; set; } = new List<string>();

        // 🎯【一對一核心】：每個圖檔類型對應其獨立的來源與路徑設定
        public Dictionary<string, ImageTypeDetail> TypeDetails { get; set; } = new Dictionary<string, ImageTypeDetail>(System.StringComparer.OrdinalIgnoreCase);

        // 平台圖檔根目錄 (全平台共用或基礎路徑)
        public string PlatformImageRootPath { get; set; } = string.Empty;

        // 平台說明 (支援換行)
        public string PlatformDescription { get; set; } = string.Empty;

        // 平台專屬 Manual PDF 資料夾；舊版 JSON 已使用此欄位，模型明確化以便匯入／匯出完整保留。
        public string ManualPdfPath { get; set; } = string.Empty;

        // Softlist 第四層是否使用自行設定的圖檔／說明書路徑；false 時繼承第二層 Root。
        public bool UseCustomMediaPaths { get; set; } = false;
    }
}