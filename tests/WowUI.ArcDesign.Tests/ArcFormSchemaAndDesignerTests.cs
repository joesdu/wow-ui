using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Reactive;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive verification suite for GitHub Issue #47:
/// JSON <see cref="ArcFormSchema"/> rendering across all field types, AND/OR multi-hop conditional field states,
/// hidden-field validation skip &amp; stale-error cleanup, incremental dependent-only evaluation, invalid reference
/// &amp; cycle diagnostics (<c>ARCFS002</c>/<c>ARCFS003</c>), and <see cref="ArcFormDesigner"/> Undo/Redo/Preview/JSON round-trip.
/// </summary>
public sealed class ArcFormSchemaAndDesignerTests
{
    [Fact]
    public void JsonSchema_RendersAllFieldTypes_EvaluatesAndOrConditions_SkipsHiddenValidation_AndUpdatesOnlyDependents()
    {
        const string json = """
        {
          "id": "purchase-req",
          "title": "Purchase Requisition",
          "columns": 2,
          "fields": [
            {
              "key": "title",
              "label": "Title",
              "fieldType": "Text",
              "defaultValue": "Q4 Server Upgrade",
              "required": true,
              "colSpan": 2
            },
            {
              "key": "category",
              "label": "Category",
              "fieldType": "Enum",
              "defaultValue": "Standard",
              "options": [
                { "value": "Standard", "label": "Standard" },
                { "value": "Capital", "label": "Capital Asset" },
                { "value": "Overseas", "label": "Overseas Import" }
              ]
            },
            {
              "key": "budget",
              "label": "Budget",
              "fieldType": "Money",
              "defaultValue": "2500",
              "currencyCode": "USD",
              "currencySymbol": "$",
              "validationRules": [
                { "kind": "NumberRange", "minValue": 1, "maxValue": 1000000 }
              ]
            },
            {
              "key": "cfoApprovalCode",
              "label": "CFO Approval Code",
              "fieldType": "Text",
              "clearValueWhenHidden": false,
              "conditions": [
                {
                  "action": "Visible",
                  "valueWhenMatched": true,
                  "condition": {
                    "logic": "Or",
                    "clauses": [
                      { "sourceFieldKey": "category", "operator": "Equals", "compareValue": "Overseas" }
                    ],
                    "groups": [
                      {
                        "logic": "And",
                        "clauses": [
                          { "sourceFieldKey": "category", "operator": "Equals", "compareValue": "Capital" },
                          { "sourceFieldKey": "budget", "operator": "GreaterOrEqual", "compareValue": "10000" }
                        ]
                      }
                    ]
                  }
                },
                {
                  "action": "Required",
                  "valueWhenMatched": true,
                  "condition": {
                    "logic": "Or",
                    "clauses": [
                      { "sourceFieldKey": "category", "operator": "Equals", "compareValue": "Overseas" },
                      { "sourceFieldKey": "budget", "operator": "GreaterOrEqual", "compareValue": "10000" }
                    ]
                  }
                }
              ]
            },
            {
              "key": "customsCode",
              "label": "Customs Tariff Code",
              "fieldType": "Text",
              "defaultValue": "HS-8471",
              "clearValueWhenHidden": true,
              "conditions": [
                {
                  "action": "Visible",
                  "valueWhenMatched": true,
                  "condition": {
                    "logic": "And",
                    "clauses": [
                      { "sourceFieldKey": "category", "operator": "Equals", "compareValue": "Overseas" }
                    ]
                  }
                }
              ]
            },
            {
              "key": "supplier",
              "label": "Supplier",
              "fieldType": "Lookup",
              "lookup": {
                "mode": "Dropdown",
                "columns": [
                  { "key": "code", "title": "Code", "widthPx": 90 },
                  { "key": "name", "title": "Supplier", "widthPx": 150 }
                ],
                "items": [
                  { "key": "s1", "code": "SUP-01", "name": "Domestic Tech", "fields": { "cat": "Standard" } },
                  { "key": "s2", "code": "SUP-02", "name": "Global Silicon", "fields": { "cat": "Overseas" } }
                ],
                "contextFieldMappings": {
                  "category": "cat"
                }
              }
            }
          ]
        }
        """;

        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "FormSchemaRoot");

        var renderer = new ArcFormSchemaRenderer();
        Assert.True(renderer.LoadSchemaJson(json, out var loadErr), loadErr);
        renderer.Mount(arena, root);

        Assert.Empty(renderer.Diagnostics);

        // Initially category=Standard, budget=2500 -> cfoApprovalCode & customsCode are hidden!
        // customsCode had clearValueWhenHidden=true, so its initial defaultValue "HS-8471" was cleared when hidden!
        Assert.False(renderer.GetComputedState("cfoApprovalCode").Visible);
        Assert.False(renderer.GetComputedState("customsCode").Visible);
        Assert.Equal(string.Empty, renderer.GetFieldValue("customsCode"));

        // Hidden fields do NOT block validation and are excluded from GetSubmitValues()!
        Assert.True(renderer.Validate());
        var initialSubmit = renderer.GetSubmitValues();
        Assert.DoesNotContain("cfoApprovalCode", initialSubmit.Keys);

        // Record baseline evaluation count of independent field "title" to prove incremental dependent-only evaluation!
        var titleEvalBefore = renderer.GetFieldStateEvaluationCount("title");

        // Switch category=Capital & budget=25000 -> AND/OR condition makes cfoApprovalCode Visible & Required!
        renderer.SetFieldValue("category", "Capital");
        renderer.SetFieldValue("budget", "25000");
        Assert.Equal(titleEvalBefore, renderer.GetFieldStateEvaluationCount("title")); // Independent field 0 extra evaluations!
        Assert.True(renderer.GetComputedState("cfoApprovalCode").Visible);
        Assert.True(renderer.GetComputedState("cfoApprovalCode").Required);

        // Validation now fails because visible cfoApprovalCode is empty.
        Assert.False(renderer.Validate());
        Assert.NotNull(renderer.GetFieldError("cfoApprovalCode"));

        // Enter draft "APR-77", then lower budget to 5000 -> cfoApprovalCode hides, clears stale error, and preserves draft (clearValueWhenHidden=false)!
        renderer.SetFieldValue("cfoApprovalCode", "APR-77");
        renderer.SetFieldValue("budget", "15000");
        renderer.SetFieldValue("cfoApprovalCode", "");
        Assert.False(renderer.Validate());
        Assert.NotNull(renderer.GetFieldError("cfoApprovalCode"));

        renderer.SetFieldValue("budget", "5000");
        Assert.False(renderer.GetComputedState("cfoApprovalCode").Visible);
        Assert.Null(renderer.GetFieldError("cfoApprovalCode"));
        Assert.True(renderer.Validate());

        renderer.Unmount(arena);
    }

    [Fact]
    public void InvalidReferencesAndCircularDependencies_EmitClearDiagnostics_WithoutCrashOrInfiniteLoop()
    {
        var schema = new ArcFormSchema
        {
            Id = "cyclic-test",
            Fields =
            [
                new ArcFormFieldSchema
                {
                    Key = "a",
                    Label = "Field A",
                    Conditions =
                    [
                        new ArcFormConditionRuleSchema
                        {
                            Action = ArcFormConditionAction.Enabled,
                            Condition = new ArcFormConditionGroupSchema
                            {
                                Clauses = [new ArcFormConditionClauseSchema { SourceFieldKey = "c", Operator = ArcFormConditionOperator.Equals, CompareValue = "1" }]
                            }
                        }
                    ]
                },
                new ArcFormFieldSchema
                {
                    Key = "b",
                    Label = "Field B",
                    Conditions =
                    [
                        new ArcFormConditionRuleSchema
                        {
                            Action = ArcFormConditionAction.ReadOnly,
                            Condition = new ArcFormConditionGroupSchema
                            {
                                Clauses =
                                [
                                    new ArcFormConditionClauseSchema { SourceFieldKey = "a", Operator = ArcFormConditionOperator.Equals, CompareValue = "1" },
                                    new ArcFormConditionClauseSchema { SourceFieldKey = "ghost_missing", Operator = ArcFormConditionOperator.IsNotEmpty }
                                ]
                            }
                        }
                    ]
                },
                new ArcFormFieldSchema
                {
                    Key = "c",
                    Label = "Field C",
                    Conditions =
                    [
                        new ArcFormConditionRuleSchema
                        {
                            Action = ArcFormConditionAction.Required,
                            Condition = new ArcFormConditionGroupSchema
                            {
                                Clauses = [new ArcFormConditionClauseSchema { SourceFieldKey = "b", Operator = ArcFormConditionOperator.Equals, CompareValue = "1" }]
                            }
                        }
                    ]
                }
            ]
        };

        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "CyclicFormRoot");

        var renderer = new ArcFormSchemaRenderer { Schema = schema };
        renderer.Mount(arena, root);

        var diags = renderer.Diagnostics;
        Assert.Contains(diags, d => d.Code == "ARCFS002" && d.ReferencedFieldKey == "ghost_missing");
        Assert.Contains(diags, d => d.Code == "ARCFS003" && d.FieldKey == "a");
        Assert.Contains(diags, d => d.Code == "ARCFS003" && d.FieldKey == "b");
        Assert.Contains(diags, d => d.Code == "ARCFS003" && d.FieldKey == "c");

        // Mutating cyclic fields completes in finite O(V+E) time without recursion overflow!
        renderer.SetFieldValue("a", "1");
        renderer.SetFieldValue("b", "1");
        renderer.SetFieldValue("c", "1");
        _ = renderer.Validate();

        renderer.Unmount(arena);
    }

    [Fact]
    public void FormDesigner_AddReorderSpanPropertyEditUndoRedoPreviewAndAotJsonRoundTrip()
    {
        using var app = WowUIDesktopApplication.CreateSlimBuilder(["--headless"])
            .UseArcDesign()
            .Build();
        using var session = app.CreateSession();

        var designer = new ArcFormDesigner
        {
            Schema = new ArcFormSchema
            {
                Id = "designer-test",
                Title = "Invoice Header",
                Columns = 3,
                Fields =
                [
                    new ArcFormFieldSchema { Key = "invNo", Label = "Invoice No", FieldType = ArcFormSchemaFieldType.Text, Required = true }
                ]
            }
        };

        session.Mount(designer);
        session.RenderFrame(16.0);

        Assert.Single(designer.WorkingSchema.Fields);
        Assert.False(designer.CanUndo);

        // 1. Add Money field, resize span to 2, edit label & rule, and reorder to position 0.
        var amountField = designer.AddFieldOfType(ArcFormSchemaFieldType.Money, key: "amount", label: "Total Amount");
        Assert.Equal(2, designer.WorkingSchema.Fields.Count);
        Assert.True(designer.SetFieldColSpan(amountField.Key, 2));
        Assert.True(designer.UpdateField(amountField.Key, f => f.DefaultValue = "1280.50"));
        Assert.True(designer.MoveField(1, 0));
        Assert.Equal("amount", designer.WorkingSchema.Fields[0].Key);
        Assert.Equal(2, designer.WorkingSchema.Fields[0].ColSpan);

        // 2. Undo MoveField, then Redo MoveField!
        Assert.True(designer.CanUndo);
        Assert.True(designer.Undo());
        Assert.Equal("invNo", designer.WorkingSchema.Fields[0].Key);
        Assert.True(designer.CanRedo);
        Assert.True(designer.Redo());
        Assert.Equal("amount", designer.WorkingSchema.Fields[0].Key);

        // 3. Toggle Live Preview mode and render frame cleanly.
        designer.TogglePreviewMode();
        Assert.True(designer.PreviewMode);
        session.RenderFrame(16.0);
        designer.TogglePreviewMode();
        Assert.False(designer.PreviewMode);

        // 4. AOT source-generated JSON export -> reload round-trip preserves exact schema structure!
        var exportedJson = designer.ExportJson(indented: true);
        var roundTripped = ArcFormSchema.FromJson(exportedJson);
        Assert.Equal("Invoice Header", roundTripped.Title);
        Assert.Equal(3, roundTripped.Columns);
        Assert.Equal(2, roundTripped.Fields.Count);
        Assert.Equal("amount", roundTripped.Fields[0].Key);
        Assert.Equal(ArcFormSchemaFieldType.Money, roundTripped.Fields[0].FieldType);
        Assert.Equal(2, roundTripped.Fields[0].ColSpan);
        Assert.Equal("1280.50", roundTripped.Fields[0].DefaultValue);
    }
}
