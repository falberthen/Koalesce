namespace Koalesce.Tests.RestAPIs;

public class CustomersApi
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
                "info": { "title": "Customers API", "version": "v1" },
                "paths": {
                    "/api/customers": {
                        "get": {
                            "summary": "Get Customers",
                            "responses": {
                                "200": {
                                    "description": "OK",
                                    "content": {
                                        "application/json": {
                                            "schema": {
                                                "type": "array",
                                                "items": { "$ref": "#/components/schemas/Customer" }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    },
                    "/api/customers/{id}": {
                        "get": {
                            "summary": "Get Customer by Id",
                            "parameters": [
                                { "name": "id", "in": "path", "required": true, "schema": { "type": "string" } }
                            ],
                            "responses": {
                                "200": {
                                    "description": "OK",
                                    "content": {
                                        "application/json": {
                                            "schema": { "$ref": "#/components/schemas/CustomerDetails" }
                                        }
                                    }
                                }
                            }
                        }
                    }
                },
                "components": {
                    "schemas": {
                        "Customer": {
                            "type": "object",
                            "properties": {
                                "id": { "type": "string", "format": "uuid" },
                                "name": { "type": "string" }
                            }
                        },
                        "CustomerDetails": {
                            "type": "object",
                            "properties": {
                                "id": { "type": "string", "format": "uuid" },
                                "name": { "type": "string" },
                                "email": { "type": "string" },
                                "address": { "type": "string" }
                            }
                        }
                    },
                    "securitySchemes": {
                        "bearerAuth": {
                            "type": "http",
                            "scheme": "bearer",
                            "bearerFormat": "JWT"
                        }
                    }
                },
                "security": [
                    { "bearerAuth": [] }
                ],
                "tags": [
                   {
                      "name": "Customers",
                      "description": "Operations related to customers"
                   }
                ]
            }
            """;
			return Results.Text(json, MediaTypeNames.Application.Json);
		});

		return app;
	}
}
