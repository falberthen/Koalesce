namespace Koalesce.Tests.RestAPIs;

public class InventoryApi
{
	public static WebApplication Create()
	{
		var builder = WebApplication.CreateBuilder();

		// Port 0 lets the system choose a free port.
		builder.WebHost.UseKestrel()
			.UseUrls("http://127.0.0.1:0");

		var app = builder.Build();

		app.MapGet("/swagger/v1/swagger.json", async () =>
		{
			var json = """
            {
                "openapi": "3.0.1",
                "info": { "title": "Inventory API", "version": "v1" },
                "paths": {
                    "/api/products": {
                        "get": {
                            "summary": "Get Inventory Products",
                            "responses": {
                                "200": {
                                    "description": "OK",
                                    "content": {
                                        "application/json": {
                                            "schema": {
                                                "type": "array",
                                                "items": { "$ref": "#/components/schemas/Product" }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                },
                "components": {
                    "schemas": {
                        "Product": {
                            "type": "object",
                            "properties": {
                                "id": { "type": "string", "format": "uuid" },
                                "name": { "type": "string" },
                                "quantityInStock": { "type": "integer" }
                            }
                        }
                    }
                },
                "tags": [
                    {
                        "name": "Inventory Products",
                        "description": "Operations related to inventory products"
                    }
                ]
            }
            """;
			return Results.Text(json, MediaTypeNames.Application.Json);
		});

		return app;
	}
}
