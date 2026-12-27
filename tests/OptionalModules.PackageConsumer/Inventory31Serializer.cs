#if NET10_0_OR_GREATER
using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Writers;
using Swashbuckle.AspNetCore.Swagger;

// 仅替换测试宿主中的库存样本，订单仍走 Swashbuckle 的 3.0 序列化。
internal sealed class Inventory31Serializer(string basePath = "/") : ISwaggerDocumentSerializer
{
    public void SerializeDocument(OpenApiDocument document, IOpenApiWriter writer, Microsoft.OpenApi.OpenApiSpecVersion version)
    {
        if (document.Info.Version != "2")
        {
            document.SerializeAsV3(writer);
            return;
        }
        writer.WriteRaw($$$"""
            {
              "openapi": "3.1.0",
              "servers": {{{System.Text.Json.JsonSerializer.Serialize(new[] { new { url = basePath } })}}},
              "info": { "title": "Inventory API", "version": "2" },
              "paths": {
                "/api/inventory": {
                  "get": {
                    "tags": ["Inventory"], "summary": "List inventory", "operationId": "listInventory",
                    "responses": {
                      "200": {
                        "description": "OK",
                        "content": { "application/json": { "schema": { "$ref": "#/components/schemas/InventoryItem" } } }
                      }
                    }
                  },
                  "post": {
                    "tags": ["Inventory"], "summary": "Save inventory", "operationId": "saveInventory",
                    "requestBody": {
                      "required": true,
                      "content": {
                        "application/json": {
                          "schema": { "$ref": "#/components/schemas/InventoryWrite" },
                          "example": {
                            "sku": "draft", "label": null, "quantity": 1,
                            "source": { "supplierId": "S1" }, "note": "draft",
                            "batches": [[{ "sku": "sample-row", "label": null, "quantity": 3 }]]
                          }
                        }
                      }
                    },
                    "responses": {
                      "200": {
                        "description": "Saved inventory",
                        "content": { "application/json": { "schema": { "$ref": "#/components/schemas/InventoryWrite" } } }
                      }
                    }
                  }
                }
              },
              "components": {
                "schemas": {
                  "Warehouse": {
                    "type": "object", "required": ["warehouseId"],
                    "properties": { "warehouseId": { "type": "string" } }
                  },
                  "Supplier": {
                    "type": "object", "required": ["supplierId"],
                    "properties": { "supplierId": { "type": "string" } }
                  },
                  "InventoryWrite": {
                    "type": "object",
                    "properties": {
                      "sku": { "type": "string" },
                      "label": { "type": ["string", "null"] },
                      "quantity": { "type": ["integer", "string"] },
                      "source": { "description": "oneOf · Warehouse | Supplier", "oneOf": [
                        { "$ref": "#/components/schemas/Warehouse" }, { "$ref": "#/components/schemas/Supplier" }
                      ] },
                      "note": { "description": "anyOf · string | null", "anyOf": [{ "type": "string" }, { "type": "null" }] },
                      "batches": { "description": "InventoryItem[][]", "type": "array", "items": {
                        "type": "array", "items": { "$ref": "#/components/schemas/InventoryItem" }
                      } }
                    }
                  },
                  "InventoryItem": {
                    "type": "object",
                    "properties": {
                      "sku": { "type": "string" },
                      "label": { "type": ["string", "null"] },
                      "quantity": { "type": ["integer", "string"] }
                    }
                  }
                }
              }
            }
            """);
    }
}
#endif
