using System.Text.Json;
using SkiaSharp;
using TenonReport.Contracts;

namespace TenonReport.Sample.Host;

public sealed record OrderSnapshot(
    string OrderId,
    string Title,
    string SnapshotVersion,
    int ItemCount,
    bool Restricted,
    IReadOnlySet<string> AllowedRoles,
    JsonElement Data);

public sealed record DesignerSample(string Key, string Label, JsonElement Data, string CatalogKey = SampleDomainData.CatalogKey);

/// <summary>示例宿主的虚构业务数据：字段目录、设计态样例、业务单据快照、受控图片资源与初始模板。</summary>
public static class SampleDomainData
{
    public const string CatalogKey = "purchase-order";
    public const string DefaultTemplateKey = "purchase-order-default";
    public const string InspectionCatalogKey = "inspection-report";
    public const string DefaultInspectionTemplateKey = "inspection-report-default";

    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> AuthorizedResourcesCache = new(BuildAuthorizedResources);

    public static IReadOnlyDictionary<string, byte[]> CreateAuthorizedResources() => AuthorizedResourcesCache.Value;

    public static DataCatalog? CreateCatalogByKey(string catalogKey) => catalogKey switch
    {
        CatalogKey => CreateDefaultCatalog(),
        InspectionCatalogKey => CreateInspectionCatalog(),
        _ => null
    };

    public static DataCatalog CreateDefaultCatalog() => new()
    {
        CatalogKey = CatalogKey,
        Version = "1.0",
        Fields =
        [
            new FieldDescriptor { FieldKey = "orderNo", Label = "单号", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "PO-20261216-001" },
            new FieldDescriptor { FieldKey = "orderDate", Label = "日期", DataType = FieldDataType.Date, Required = true, Nullable = false, SampleValue = "2026-12-16" },
            new FieldDescriptor { FieldKey = "vendorName", Label = "供应商", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "北辰精密器材有限公司" },
            new FieldDescriptor { FieldKey = "warehouseName", Label = "收货仓库", DataType = FieldDataType.String, SampleValue = "一号成品仓" },
            new FieldDescriptor { FieldKey = "remark", Label = "备注", DataType = FieldDataType.String, SampleValue = "按合同约定分批验收入库" },
            new FieldDescriptor { FieldKey = "totalAmount", Label = "合计金额", DataType = FieldDataType.Number, Decimals = 2, Unit = "元", SampleValue = "13158.00" },
            new FieldDescriptor { FieldKey = "buyer", Label = "采购经办", DataType = FieldDataType.String, SampleValue = "陈经办" },
            new FieldDescriptor { FieldKey = "reviewer", Label = "财务复核", DataType = FieldDataType.String, SampleValue = "林复核" },
            new FieldDescriptor { FieldKey = "approver", Label = "部门审批", DataType = FieldDataType.String, SampleValue = "周审批" },
            new FieldDescriptor { FieldKey = "signDate", Label = "签字日期", DataType = FieldDataType.Date, SampleValue = "2026-12-16" },
            new FieldDescriptor { FieldKey = "companyName", Label = "企业名称", DataType = FieldDataType.String, SampleValue = "星河制造集团有限公司" },
            new FieldDescriptor { FieldKey = "documentRevision", Label = "版本号", DataType = FieldDataType.String, SampleValue = "V1.0" },
            new FieldDescriptor { FieldKey = "classification", Label = "密级", DataType = FieldDataType.String, SampleValue = "内部受控" },
            new FieldDescriptor
            {
                FieldKey = "items",
                Label = "订单明细",
                DataType = FieldDataType.Collection,
                Children =
                [
                    new FieldDescriptor { FieldKey = "itemCode", Label = "编码", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "R0001Z" },
                    new FieldDescriptor { FieldKey = "itemName", Label = "品名规格", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "工业标准件-01" },
                    new FieldDescriptor { FieldKey = "quantity", Label = "数量", DataType = FieldDataType.Number, Required = true, Nullable = false, Decimals = 0, Unit = "件", SampleValue = "42" },
                    new FieldDescriptor { FieldKey = "unitPrice", Label = "单价", DataType = FieldDataType.Number, Required = true, Nullable = false, Decimals = 2, Unit = "元", SampleValue = "62.50" },
                    new FieldDescriptor { FieldKey = "lineAmount", Label = "金额", DataType = FieldDataType.Number, Required = true, Nullable = false, Decimals = 2, Unit = "元", SampleValue = "2625.00" },
                    new FieldDescriptor { FieldKey = "itemNote", Label = "行备注", DataType = FieldDataType.String, SampleValue = "防潮密封包装并随箱附质检单" }
                ]
            }
        ]
    };

    public static IReadOnlyList<DesignerSample> CreateDesignerSamples(string? catalogKey = null) =>
        string.Equals(catalogKey, InspectionCatalogKey, StringComparison.Ordinal)
            ? CreateInspectionDesignerSamples()
            :
            [
                new("sample-5", "常规订单（5 条明细）", BuildOrderData("PO-20261216-005", 5), CatalogKey),
                new("sample-91", "大批量订单（91 条明细）", BuildOrderData("PO-20261216-091", 91), CatalogKey),
                new("sample-empty", "空明细订单", BuildOrderData("PO-20261216-000", 0), CatalogKey),
                new("sample-missing-qty", "缺少数量（校验异常）", BuildOrderData("PO-20261216-ERR", 5, missingQuantityOnSecondRow: true), CatalogKey),
                new("sample-blank-orderno", "单号纯空格（校验异常）", BuildOrderData("   ", 5), CatalogKey),
                new("sample-invalid-date", "非法日期（校验异常）", BuildOrderData("PO-20261216-DATE", 5, overrideOrderDate: "2026-02-30"), CatalogKey)
            ];

    public static IReadOnlyList<DesignerSample> CreateInspectionDesignerSamples() =>
    [
        new("insp-short", "常规巡检（2 分区）", BuildInspectionData("INSP-20261216-S01", zoneCount: 2, longNarrative: false), InspectionCatalogKey),
        new("insp-long", "综合巡检（4 分区多页）", BuildInspectionData("INSP-20261216-L04", zoneCount: 4, longNarrative: true), InspectionCatalogKey),
        new("insp-missing-required", "缺少实测值（校验异常）", BuildInspectionData("INSP-20261216-ERR", zoneCount: 2, longNarrative: false, missingMeasuredValue: true), InspectionCatalogKey),
        new("insp-unauthorized-image", "未授权图片（校验异常）", BuildInspectionData("INSP-20261216-IMG", zoneCount: 2, longNarrative: false, diagramKey: "unauthorized-external-key"), InspectionCatalogKey)
    ];

    public static DesignerSample? FindDesignerSample(string sampleKey) =>
        CreateDesignerSamples(CatalogKey)
            .Concat(CreateInspectionDesignerSamples())
            .FirstOrDefault(s => string.Equals(s.Key, sampleKey, StringComparison.Ordinal));

    public static IReadOnlyList<OrderSnapshot> CreateOrders() =>
    [
        new("PO-2026-0005", "采购单 PO-2026-0005（5 条明细）", "snap-v1", 5, false,
            new HashSet<string> { "business-user", "admin" }, BuildOrderData("PO-2026-0005", 5)),
        new("PO-2026-0091", "采购单 PO-2026-0091（91 条明细）", "snap-v1", 91, false,
            new HashSet<string> { "business-user", "admin" }, BuildOrderData("PO-2026-0091", 91)),
        new("PO-RESTRICTED-999", "受限采购单 PO-RESTRICTED-999", "snap-v1", 3, true,
            new HashSet<string> { "admin" }, BuildOrderData("PO-RESTRICTED-999", 3))
    ];

    public static IReadOnlyList<OrderSnapshot> CreateInspections() =>
    [
        new("INSP-2026-0101", "巡检报告 INSP-2026-0101（2 分区）", "snap-v1", 2, false,
            new HashSet<string> { "business-user", "admin" }, BuildInspectionData("INSP-2026-0101", zoneCount: 2, longNarrative: false)),
        new("INSP-2026-0208", "巡检报告 INSP-2026-0208（4 分区多页）", "snap-v1", 4, false,
            new HashSet<string> { "business-user", "admin" }, BuildInspectionData("INSP-2026-0208", zoneCount: 4, longNarrative: true)),
        new("INSP-RESTRICTED-900", "受限巡检报告 INSP-RESTRICTED-900", "snap-v1", 2, true,
            new HashSet<string> { "admin" }, BuildInspectionData("INSP-RESTRICTED-900", zoneCount: 2, longNarrative: false))
    ];

    public static OrderSnapshot? FindDocumentById(string documentId) =>
        CreateOrders()
            .Concat(CreateInspections())
            .FirstOrDefault(d => string.Equals(d.OrderId, documentId, StringComparison.Ordinal));

    public static JsonElement BuildOrderData(
        string orderNo,
        int rowCount,
        bool missingQuantityOnSecondRow = false,
        object? overrideOrderDate = null)
    {
        var items = new List<Dictionary<string, object?>>(rowCount);
        decimal total = 0m;

        for (var i = 1; i <= rowCount; i++)
        {
            var qty = i == 1 ? 42 : (i % 9) + 1;
            var unitPrice = i == 1 ? 62.50m : 15.25m + i;
            var lineAmount = qty * unitPrice;
            total += lineAmount;

            var row = new Dictionary<string, object?>
            {
                ["itemCode"] = $"R{i:D4}Z",
                ["itemName"] = $"工业标准件-{i:D2}",
                ["quantity"] = qty,
                ["unitPrice"] = unitPrice,
                ["lineAmount"] = lineAmount,
                ["itemNote"] = i % 7 == 0 ? "防潮密封包装并随箱附出厂检验单，入库前需逐箱清点核对规格" : null
            };

            if (missingQuantityOnSecondRow && i == 2)
            {
                row.Remove("quantity");
            }

            items.Add(row);
        }

        return JsonSerializer.SerializeToElement(new Dictionary<string, object?>
        {
            ["orderNo"] = orderNo,
            ["orderDate"] = overrideOrderDate ?? "2026-12-16",
            ["vendorName"] = "北辰精密器材有限公司",
            ["warehouseName"] = "一号成品仓",
            ["remark"] = "按合同约定分批验收入库",
            ["totalAmount"] = total,
            ["buyer"] = "陈经办",
            ["reviewer"] = "林复核",
            ["approver"] = "周审批",
            ["signDate"] = "2026-12-16",
            ["companyName"] = rowCount > 20 ? "瀚海工业装备有限公司" : "星河制造集团有限公司",
            ["documentRevision"] = rowCount > 20 ? "V2.1" : "V1.0",
            ["classification"] = "内部受控",
            ["items"] = items
        });
    }

    public static ReportTemplate CreateBlankA4Template(string templateKey, string name) => new()
    {
        SchemaVersion = "1.0",
        TemplateKey = templateKey,
        Name = name,
        Page = new PageSettings { FontKey = "default-cjk" },
        Blocks = []
    };

    public static ReportTemplate CreateSeedPurchaseOrderTemplate() => new()
    {
        SchemaVersion = "1.0",
        TemplateKey = DefaultTemplateKey,
        Name = "标准采购订单",
        Page = new PageSettings { FontKey = "default-cjk" },
        Header = new HeaderFooterBand { LeftText = "采购订单", RightText = "第 {page} / {totalPages} 页", HeightMm = 8f },
        Footer = new HeaderFooterBand { LeftText = "TenonReport", RightText = "第 {page} / {totalPages} 页", FontSizePt = 8f, HeightMm = 7f },
        Blocks =
        [
            new TitleBlock { BlockId = "blk-title", Label = "单据标题", TextTemplate = "采购订单" },
            new FieldGridBlock
            {
                BlockId = "blk-header-fields",
                Label = "单据主信息",
                Columns = 2,
                Items =
                [
                    new FieldGridItem { ItemId = "fg-order-no", Label = "单号", FieldKey = "orderNo", Required = true },
                    new FieldGridItem { ItemId = "fg-order-date", Label = "日期", FieldKey = "orderDate", Required = true },
                    new FieldGridItem { ItemId = "fg-vendor", Label = "供应商", FieldKey = "vendorName", Required = true },
                    new FieldGridItem { ItemId = "fg-warehouse", Label = "收货仓库", FieldKey = "warehouseName" }
                ]
            },
            new TableBlock
            {
                BlockId = "blk-detail-table",
                Label = "采购明细",
                DatasetKey = "items",
                RowKeyField = "itemCode",
                ShowRowNumber = true,
                EmptyText = "暂无采购明细",
                Columns =
                [
                    new TableColumn { ColumnId = "col-seq", HeaderText = "序号", FieldKey = "@rowNumber", WidthWeight = 0.8f, Align = TextAlign.Center },
                    new TableColumn { ColumnId = "col-itemCode", HeaderText = "编码", FieldKey = "itemCode", WidthWeight = 1.6f, Required = true },
                    new TableColumn { ColumnId = "col-itemName", HeaderText = "品名规格", FieldKey = "itemName", WidthWeight = 3.2f, Required = true },
                    new TableColumn { ColumnId = "col-quantity", HeaderText = "数量", FieldKey = "quantity", WidthWeight = 1.0f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 0 } },
                    new TableColumn { ColumnId = "col-unitPrice", HeaderText = "单价", FieldKey = "unitPrice", WidthWeight = 1.4f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 2, UseGrouping = true } },
                    new TableColumn { ColumnId = "col-lineAmount", HeaderText = "金额", FieldKey = "lineAmount", WidthWeight = 1.6f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 2, UseGrouping = true } }
                ],
                SummaryCells =
                [
                    new TableSummaryCell { ColumnId = "col-itemName", Label = "总计", Align = TextAlign.Right },
                    new TableSummaryCell { ColumnId = "col-lineAmount", FieldKey = "totalAmount", Align = TextAlign.Right, Format = new FieldFormatOptions { Decimals = 2, UseGrouping = true, Prefix = "￥" } }
                ]
            },
            new SignatureGridBlock
            {
                BlockId = "blk-signature",
                Label = "审批签字区",
                Columns = 3,
                Slots =
                [
                    new SignatureSlot { SlotId = "sig-buyer", RoleTitle = "采购经办", NameFieldKey = "buyer", DateFieldKey = "signDate" },
                    new SignatureSlot { SlotId = "sig-reviewer", RoleTitle = "财务复核", NameFieldKey = "reviewer", DateFieldKey = "signDate" },
                    new SignatureSlot { SlotId = "sig-approver", RoleTitle = "部门审批", NameFieldKey = "approver", DateFieldKey = "signDate" }
                ]
            }
        ]
    };

    public static DataCatalog CreateInspectionCatalog() => new()
    {
        CatalogKey = InspectionCatalogKey,
        Version = "1.0",
        Fields =
        [
            new FieldDescriptor { FieldKey = "reportNo", Label = "巡检编号", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "INSP-2026-0208" },
            new FieldDescriptor { FieldKey = "facilityName", Label = "受检设施", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "星桥综合园区 2 号楼" },
            new FieldDescriptor { FieldKey = "inspectionDate", Label = "巡检日期", DataType = FieldDataType.Date, Required = true, Nullable = false, SampleValue = "2026-12-16" },
            new FieldDescriptor { FieldKey = "weather", Label = "现场环境", DataType = FieldDataType.String, SampleValue = "晴 · 18℃ · 湿度 46%" },
            new FieldDescriptor { FieldKey = "inspectionCategory", Label = "巡检类别", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "routine" },
            new FieldDescriptor { FieldKey = "safetyMeasures", Label = "安全防护核验", DataType = FieldDataType.String, SampleValue = "ppe,lockout" },
            new FieldDescriptor { FieldKey = "diagramResourceKey", Label = "分区示意图", DataType = FieldDataType.String, SampleValue = "insp-site-diagram" },
            new FieldDescriptor { FieldKey = "overallOverview", Label = "总体巡检综述", DataType = FieldDataType.String, SampleValue = "年度例行巡检总体运行平稳。" },
            new FieldDescriptor { FieldKey = "overallConclusion", Label = "综合判定", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "有条件通过（限期整改 2 项）" },
            new FieldDescriptor { FieldKey = "totalHazardCount", Label = "发现隐患数", DataType = FieldDataType.Number, Decimals = 0, Unit = "项", SampleValue = "2" },
            new FieldDescriptor { FieldKey = "inspector", Label = "主检工程师", DataType = FieldDataType.String, SampleValue = "赵主检" },
            new FieldDescriptor { FieldKey = "reviewer", Label = "技术复核人", DataType = FieldDataType.String, SampleValue = "钱复核" },
            new FieldDescriptor { FieldKey = "approver", Label = "安全负责人", DataType = FieldDataType.String, SampleValue = "孙批准" },
            new FieldDescriptor { FieldKey = "reviewDate", Label = "复核日期", DataType = FieldDataType.Date, SampleValue = "2026-12-16" },
            new FieldDescriptor { FieldKey = "companyName", Label = "企业名称", DataType = FieldDataType.String, SampleValue = "星桥设施管理服务有限公司" },
            new FieldDescriptor { FieldKey = "documentRevision", Label = "版本号", DataType = FieldDataType.String, SampleValue = "V1.2" },
            new FieldDescriptor { FieldKey = "classification", Label = "密级", DataType = FieldDataType.String, SampleValue = "内部公开" },
            new FieldDescriptor
            {
                FieldKey = "reviewers",
                Label = "会签审批记录",
                DataType = FieldDataType.Collection,
                Children =
                [
                    new FieldDescriptor { FieldKey = "name", Label = "签署人姓名", DataType = FieldDataType.String, SampleValue = "陈会签" },
                    new FieldDescriptor { FieldKey = "department", Label = "所属部门", DataType = FieldDataType.String, SampleValue = "安全管理部" },
                    new FieldDescriptor { FieldKey = "date", Label = "签署日期", DataType = FieldDataType.Date, SampleValue = "2026-12-16" }
                ]
            },
            new FieldDescriptor
            {
                FieldKey = "zones",
                Label = "巡检分区",
                DataType = FieldDataType.Collection,
                Children =
                [
                    new FieldDescriptor { FieldKey = "zoneCode", Label = "分区编号", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "Z-01" },
                    new FieldDescriptor { FieldKey = "zoneName", Label = "分区名称", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "配电与应急电源区" },
                    new FieldDescriptor { FieldKey = "zoneLocation", Label = "位置范围", DataType = FieldDataType.String, SampleValue = "地下一层西侧配电间" },
                    new FieldDescriptor { FieldKey = "zoneRiskLevel", Label = "风险等级", DataType = FieldDataType.String, SampleValue = "medium" },
                    new FieldDescriptor { FieldKey = "zoneNarrative", Label = "分区详细说明", DataType = FieldDataType.String, SampleValue = "设备运行状态良好，关键点位记录完整。" },
                    new FieldDescriptor { FieldKey = "zoneConclusion", Label = "分区小结", DataType = FieldDataType.String, SampleValue = "主体运行正常，需跟踪 1 项温升。" },
                    new FieldDescriptor
                    {
                        FieldKey = "items",
                        Label = "分区检查项",
                        DataType = FieldDataType.Collection,
                        Children =
                        [
                            new FieldDescriptor { FieldKey = "itemCode", Label = "项编号", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "CHK-0101" },
                            new FieldDescriptor { FieldKey = "checkPoint", Label = "检查点", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "主母排红外测温" },
                            new FieldDescriptor { FieldKey = "measuredValue", Label = "实测值", DataType = FieldDataType.Number, Required = true, Nullable = false, Decimals = 2, SampleValue = "42.35" },
                            new FieldDescriptor { FieldKey = "standardText", Label = "标准要求", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "≤ 65.00 ℃" },
                            new FieldDescriptor { FieldKey = "findingDetail", Label = "现场记录与长文说明", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "接头测温稳定，无异常放电声响。" },
                            new FieldDescriptor { FieldKey = "itemStatus", Label = "判定", DataType = FieldDataType.String, Required = true, Nullable = false, SampleValue = "合格" }
                        ]
                    }
                ]
            }
        ]
    };

    public static JsonElement BuildInspectionData(
        string reportNo,
        int zoneCount,
        bool longNarrative,
        bool missingMeasuredValue = false,
        string diagramKey = "insp-site-diagram")
    {
        var zoneTemplates = new (string Code, string Name, string Location, string Risk)[]
        {
            ("Z-01", "配电与应急电源区", "地下一层西侧主配电间", "medium"),
            ("Z-02", "消防给水与喷淋泵房", "地下二层南侧消防泵房", "high"),
            ("Z-03", "新风排烟与机房制冷区", "三层设备夹层东侧", "low"),
            ("Z-04", "屋面防雷与外围护结构", "屋顶设备平台全周界", "medium")
        };

        var zones = new List<Dictionary<string, object?>>();
        var totalHazards = 0;

        for (var z = 0; z < Math.Clamp(zoneCount, 0, zoneTemplates.Length); z++)
        {
            var meta = zoneTemplates[z];
            var itemCount = longNarrative ? 6 : 2;
            var items = new List<Dictionary<string, object?>>(itemCount);

            for (var k = 1; k <= itemCount; k++)
            {
                var itemCode = $"CHK-{z + 1:D2}{k:D2}";
                var isLongItem = longNarrative && z == 1 && k == 2;
                var detail = isLongItem
                    ? string.Join("\n", Enumerable.Range(1, 52).Select(line =>
                        $"【{itemCode} 第{line:D2}段】喷淋稳压泵组在额定工况下运行稳定，压力表读数、回流阀密封与控制柜联动信号均逐项复核，现场无渗漏并留存复核记录。"))
                    : $"按巡检规程完成目视检查与仪表复测（{itemCode}），接线端子紧固、警示标识清晰完整。";

                var status = (z == 1 && k == 1) || (z == 3 && k == 2) ? "限期整改" : "合格";
                if (status != "合格")
                {
                    totalHazards++;
                }

                var row = new Dictionary<string, object?>
                {
                    ["itemCode"] = itemCode,
                    ["checkPoint"] = $"{meta.Name}关键测点 #{k:D2}",
                    ["measuredValue"] = 36.25m + z * 4.15m + k * 0.80m,
                    ["standardText"] = z == 1 ? "0.60 ~ 1.00 MPa" : "≤ 65.00 ℃",
                    ["findingDetail"] = detail,
                    ["itemStatus"] = status
                };

                if (missingMeasuredValue && z == 0 && k == 2)
                {
                    row.Remove("measuredValue");
                }

                items.Add(row);
            }

            var narrative = longNarrative
                ? string.Join("\n", Enumerable.Range(1, 5).Select(p =>
                    $"（{meta.Code} 综述第 {p} 节）本次对{meta.Name}（{meta.Location}）开展全流程安全巡检，覆盖设备本体、管路阀门、联动告警与日常点检台账，各项实测与查验情况均已登记在册。"))
                : $"本次对{meta.Name}（{meta.Location}）完成例行现场核验，主体设备状态良好，各项关键参数在允许范围内。";

            zones.Add(new Dictionary<string, object?>
            {
                ["zoneCode"] = meta.Code,
                ["zoneName"] = meta.Name,
                ["zoneLocation"] = meta.Location,
                ["zoneRiskLevel"] = meta.Risk,
                ["zoneNarrative"] = narrative,
                ["zoneConclusion"] = $"分区 {meta.Code} 共核查 {itemCount} 项，主检人确认记录完整，复核意见已同步登记。",
                ["items"] = items
            });
        }

        var overview = longNarrative
            ? "本次对星桥综合园区 2 号楼开展季度综合安全巡检，重点覆盖供配电、消防给水、暖通空调与屋面防雷设施的运行状态、安全防护及整改复核情况。"
            : "本次对星桥综合园区 2 号楼开展常规安全巡检，重点核验配电与消防设施运行状况。";

        return JsonSerializer.SerializeToElement(new Dictionary<string, object?>
        {
            ["reportNo"] = reportNo,
            ["facilityName"] = "星桥综合园区 2 号楼",
            ["inspectionDate"] = "2026-12-16",
            ["weather"] = "晴 · 18℃ · 相对湿度 46%",
            ["inspectionCategory"] = longNarrative ? "special" : "routine",
            ["safetyMeasures"] = "ppe,lockout,gas",
            ["diagramResourceKey"] = diagramKey,
            ["overallOverview"] = overview,
            ["overallConclusion"] = totalHazards > 0 ? $"有条件通过（限期整改 {totalHazards} 项）" : "全部合格",
            ["totalHazardCount"] = totalHazards,
            ["inspector"] = "赵主检",
            ["reviewer"] = "钱复核",
            ["approver"] = "孙批准",
            ["reviewDate"] = "2026-12-16",
            ["companyName"] = longNarrative ? "华东园区物业运营管理有限公司" : "星桥设施管理服务有限公司",
            ["documentRevision"] = longNarrative ? "V3.0" : "V1.2",
            ["classification"] = "内部公开",
            ["reviewers"] = new[]
            {
                new Dictionary<string, object?> { ["name"] = "陈会签", ["department"] = "安全管理部", ["date"] = "2026-12-16" },
                new Dictionary<string, object?> { ["name"] = "周复核", ["department"] = "工程技术部", ["date"] = "2026-12-16" }
            },
            ["zones"] = zones
        });
    }

    public static ReportTemplate CreateSeedInspectionReportTemplate() => new()
    {
        SchemaVersion = "1.0",
        TemplateKey = DefaultInspectionTemplateKey,
        Name = "设施安全巡检报告",
        Page = new PageSettings { FontKey = "default-cjk" },
        Header = new HeaderFooterBand { LeftText = "设施安全巡检报告", RightText = "第 {page} / {totalPages} 页", HeightMm = 8f },
        Footer = new HeaderFooterBand { LeftText = "TenonReport", RightText = "第 {page} / {totalPages} 页", FontSizePt = 8f, HeightMm = 7f },
        Blocks =
        [
            new TitleBlock { BlockId = "blk-insp-title", Label = "报告标题", TextTemplate = "设施安全巡检报告" },
            new FieldGridBlock
            {
                BlockId = "blk-insp-meta",
                Label = "巡检基本信息",
                Columns = 2,
                Items =
                [
                    new FieldGridItem { ItemId = "fg-report-no", Label = "巡检编号", FieldKey = "reportNo", Required = true },
                    new FieldGridItem { ItemId = "fg-insp-date", Label = "巡检日期", FieldKey = "inspectionDate", Required = true },
                    new FieldGridItem { ItemId = "fg-facility", Label = "受检设施", FieldKey = "facilityName", Required = true },
                    new FieldGridItem { ItemId = "fg-weather", Label = "现场环境", FieldKey = "weather" },
                    new FieldGridItem { ItemId = "fg-conclusion", Label = "综合判定", FieldKey = "overallConclusion", Required = true },
                    new FieldGridItem { ItemId = "fg-hazards", Label = "发现隐患数", FieldKey = "totalHazardCount", Format = new FieldFormatOptions { Decimals = 0, Unit = "项" } }
                ]
            },
            new CheckGroupBlock
            {
                BlockId = "blk-insp-category",
                Label = "巡检类别",
                FieldKey = "inspectionCategory",
                Columns = 3,
                Required = true,
                Options =
                [
                    new CheckOption { OptionKey = "routine", Label = "例行巡检" },
                    new CheckOption { OptionKey = "special", Label = "专项复查" },
                    new CheckOption { OptionKey = "rectify", Label = "隐患整改复验" }
                ]
            },
            new CheckGroupBlock
            {
                BlockId = "blk-insp-safety",
                Label = "安全防护核验",
                FieldKey = "safetyMeasures",
                Columns = 3,
                Required = false,
                Options =
                [
                    new CheckOption { OptionKey = "ppe", Label = "个人防护装备到位" },
                    new CheckOption { OptionKey = "lockout", Label = "停电挂牌上锁确认" },
                    new CheckOption { OptionKey = "gas", Label = "气体监测读数正常" }
                ]
            },
            new ImageBlock
            {
                BlockId = "blk-insp-diagram",
                Label = "巡检分区示意图",
                ResourceKeyField = "diagramResourceKey",
                WidthMm = 92f,
                HeightMm = 32f,
                Align = TextAlign.Center,
                Required = true,
                CaptionTemplate = "图 1 · {{facilityName}} 巡检分区示意（编号 {{reportNo}}）"
            },
            new ParagraphBlock
            {
                BlockId = "blk-insp-overview",
                Label = "总体巡检综述",
                TextTemplate = "{{overallOverview}}",
                KeepWithNext = true
            },
            new GroupBlock
            {
                BlockId = "blk-insp-zones",
                Label = "巡检分区明细",
                DatasetKey = "zones",
                GroupKeyField = "zoneCode",
                HeaderTemplate = "分区 {{@groupNumber}} · {{zoneCode}} {{zoneName}}（{{zoneLocation}}）",
                FooterTemplate = "分区小结：{{zoneConclusion}}",
                KeepHeaderWithFirstChild = true,
                RepeatHeaderOnPages = true,
                ContinuationSuffix = "（续）",
                EmptyText = "本次巡检暂无分区记录",
                Children =
                [
                    new ParagraphBlock
                    {
                        BlockId = "blk-zone-narrative",
                        Label = "分区详细说明",
                        TextTemplate = "{{zoneNarrative}}",
                        KeepWithNext = true
                    },
                    new TableBlock
                    {
                        BlockId = "blk-zone-items",
                        Label = "分区检查明细表",
                        DatasetKey = "items",
                        RowKeyField = "itemCode",
                        ShowRowNumber = true,
                        RepeatHeaderOnPages = true,
                        KeepHeaderWithFirstRow = true,
                        EmptyText = "该分区暂无检查明细项",
                        Columns =
                        [
                            new TableColumn { ColumnId = "col-z-seq", HeaderText = "序号", FieldKey = "@rowNumber", WidthWeight = 0.7f, Align = TextAlign.Center },
                            new TableColumn { ColumnId = "col-z-code", HeaderText = "项编号", FieldKey = "itemCode", WidthWeight = 1.4f, Required = true },
                            new TableColumn { ColumnId = "col-z-point", HeaderText = "检查点", FieldKey = "checkPoint", WidthWeight = 2.0f, Required = true },
                            new TableColumn { ColumnId = "col-z-val", HeaderText = "实测值", FieldKey = "measuredValue", WidthWeight = 1.2f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 2 } },
                            new TableColumn { ColumnId = "col-z-detail", HeaderText = "现场记录与说明", FieldKey = "findingDetail", WidthWeight = 4.0f, Required = true, AllowRowSplit = true, ContinuationPrefixTemplate = "（续 {rowKey}）" },
                            new TableColumn { ColumnId = "col-z-status", HeaderText = "判定", FieldKey = "itemStatus", WidthWeight = 1.1f, Align = TextAlign.Center, Required = true }
                        ]
                    }
                ]
            },
            new SignatureGridBlock
            {
                BlockId = "blk-insp-signature",
                Label = "巡检复核签字区",
                Columns = 3,
                KeepTogether = KeepTogetherMode.Required,
                Slots =
                [
                    new SignatureSlot { SlotId = "sig-inspector", RoleTitle = "主检工程师", NameFieldKey = "inspector", DateFieldKey = "reviewDate", MinHeightMm = 26f },
                    new SignatureSlot { SlotId = "sig-reviewer", RoleTitle = "技术复核人", NameFieldKey = "reviewer", DateFieldKey = "reviewDate", MinHeightMm = 26f },
                    new SignatureSlot { SlotId = "sig-approver", RoleTitle = "安全负责人", NameFieldKey = "approver", DateFieldKey = "reviewDate", MinHeightMm = 26f }
                ]
            }
        ]
    };

    private static IReadOnlyDictionary<string, byte[]> BuildAuthorizedResources()
    {
        return new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["insp-site-diagram"] = RenderSchematicPng(368, 128, new SKColor(239, 246, 255), new SKColor(37, 99, 235)),
            ["insp-stamp-verified"] = RenderSchematicPng(160, 80, new SKColor(240, 253, 244), new SKColor(22, 163, 74))
        };
    }

    /// <summary>纯几何绘制的虚构示意 PNG，不依赖外部二进制资产或字体。</summary>
    private static byte[] RenderSchematicPng(int width, int height, SKColor bg, SKColor accent)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(bg);

        using var border = new SKPaint { Style = SKPaintStyle.Stroke, Color = accent, StrokeWidth = 2f, IsAntialias = true };
        using var zoneFill = new SKPaint { Style = SKPaintStyle.Fill, Color = accent.WithAlpha(36), IsAntialias = true };
        using var linePaint = new SKPaint { Style = SKPaintStyle.Stroke, Color = accent, StrokeWidth = 1.5f, IsAntialias = true };

        canvas.DrawRect(4, 4, width - 8, height - 8, border);
        var cols = 4;
        var gap = 10f;
        var boxW = (width - 24f - gap * (cols - 1)) / cols;
        var boxH = height - 32f;
        for (var i = 0; i < cols; i++)
        {
            var x = 12f + i * (boxW + gap);
            var rect = SKRect.Create(x, 16f, boxW, boxH);
            canvas.DrawRect(rect, zoneFill);
            canvas.DrawRect(rect, border);
            canvas.DrawLine(rect.Left + 6, rect.MidY, rect.Right - 6, rect.MidY, linePaint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
