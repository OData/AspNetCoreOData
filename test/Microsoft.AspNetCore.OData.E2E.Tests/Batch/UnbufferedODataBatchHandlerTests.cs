//-----------------------------------------------------------------------------
// <copyright file="UnbufferedODataBatchHandlerTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OData.Batch;
using Microsoft.AspNetCore.OData.E2E.Tests.Commons;
using Microsoft.AspNetCore.OData.TestCommon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Batch
{
    public class UnbufferedBatchHandlerCUDBatchTests : WebApiTestBase<UnbufferedBatchHandlerCUDBatchTests>
    {
        private static readonly string[] requestContextHeaders =
        {
        "Authorization",
        "Cookie",
        "Proxy-Authorization",
        "X-MS-Client-Principal",
        "X-MS-API-ROLE",
        "X-Forwarded-For",
        "X-MS-Client-Principal-Id",
        "X-MS-TOKEN-AAD-ID-TOKEN",
        "X-MS-TOKEN-GOOGLE-ACCESS-TOKEN",
    };

        private static IEdmModel edmModel;

        public UnbufferedBatchHandlerCUDBatchTests(WebApiTestFixture<UnbufferedBatchHandlerCUDBatchTests> fixture)
            : base(fixture)
        {
        }

        protected static void UpdateConfigureServices(IServiceCollection services)
        {
            services.ConfigureControllers(typeof(DefaultBatchCustomersController), typeof(DefaultBatchOrdersController));

            edmModel = GetEdmModel();
            services.AddControllers().AddOData(opt =>
            {
                opt.EnableQueryFeatures();
                opt.EnableContinueOnErrorHeader = true;
                opt.AddRouteComponents("UnbufferedBatch", edmModel, new UnbufferedODataBatchHandler());
            });
        }

        protected static void UpdateConfigure(IApplicationBuilder app)
        {
            app.UseODataBatching();
            app.UseRouting();
            app.Use(async (context, next) =>
            {
                if (context.Request.Headers.ContainsKey("X-Test-Capture-Authentication-Headers"))
                {
                    foreach (string headerName in requestContextHeaders)
                    {
                        string value = context.Request.Headers[headerName].ToString();
                        context.Response.Headers["X-Observed-" + headerName] =
                            string.IsNullOrEmpty(value) ? "<absent>" : value;
                    }

                    context.Response.Headers["X-Observed-Accept"] = context.Request.Headers["Accept"].ToString();
                    context.Response.Headers["X-Observed-X-MS-CORRELATION-ID"] =
                        context.Request.Headers["X-MS-CORRELATION-ID"].ToString();
                    context.Response.Headers["X-Observed-X-Control-Header"] =
                        context.Request.Headers["X-Control-Header"].ToString();
                }

                await next();
            });
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
            });
        }

        protected static IEdmModel GetEdmModel()
        {
            ODataModelBuilder builder = new ODataConventionModelBuilder();
            EntitySetConfiguration<DefaultBatchCustomer> customers = builder.EntitySet<DefaultBatchCustomer>("DefaultBatchCustomers");
            builder.EntitySet<DefaultBatchOrder>("DefaultBatchOrders");
            customers.EntityType.Collection.Action("OddCustomers").ReturnsCollectionFromEntitySet<DefaultBatchCustomer>("DefaultBatchCustomers");
            builder.MaxDataServiceVersion = builder.DataServiceVersion;
            builder.Namespace = typeof(DefaultBatchCustomer).Namespace;
            return builder.GetEdmModel();
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(true, false)]
        public async Task BatchSubRequestAuthenticationHeaders_RespectOuterRequest(bool useJsonBatch, bool includeOuterHeaders)
        {
            IDictionary<string, string> observedHeaders = await SendAuthenticationHeaderBatchAsync(
                useJsonBatch,
                includeOuterHeaders);

            foreach (string headerName in requestContextHeaders)
            {
                Assert.Equal(
                    includeOuterHeaders ? GetOuterHeaderValue(headerName) : "<absent>",
                    observedHeaders[headerName]);
            }

            Assert.Equal("application/json", observedHeaders["Accept"]);
            Assert.Equal("inner-correlation", observedHeaders["X-MS-CORRELATION-ID"]);
            Assert.Equal("inner-control", observedHeaders["X-Control-Header"]);
        }

        private async Task<IDictionary<string, string>> SendAuthenticationHeaderBatchAsync(
            bool useJsonBatch,
            bool includeOuterHeaders)
        {
            HttpClient client = CreateClient();
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "UnbufferedBatch/$batch");
            request.Headers.TryAddWithoutValidation("X-Test-Capture-Authentication-Headers", "true");

            if (includeOuterHeaders)
            {
                foreach (string headerName in requestContextHeaders)
                {
                    request.Headers.TryAddWithoutValidation(headerName, GetOuterHeaderValue(headerName));
                }
            }

            request.Content = useJsonBatch
                ? CreateJsonAuthenticationHeaderBatchContent()
                : CreateMultipartAuthenticationHeaderBatchContent();
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(
                useJsonBatch ? "application/json" : "multipart/mixed"));

            HttpResponseMessage response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var observedHeaders = new Dictionary<string, string>();
            Stream responseStream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage responseMessage = new ODataMessageWrapper(responseStream, response.Content.Headers);
            using ODataMessageReader messageReader = new ODataMessageReader(
                responseMessage,
                new ODataMessageReaderSettings(),
                edmModel);
            ODataBatchReader batchReader = messageReader.CreateODataBatchReader();

            while (batchReader.Read())
            {
                if (batchReader.State == ODataBatchReaderState.Operation)
                {
                    ODataBatchOperationResponseMessage operationMessage = batchReader.CreateOperationResponseMessage();
                    Assert.Equal(StatusCodes.Status200OK, operationMessage.StatusCode);
                    foreach (string headerName in requestContextHeaders)
                    {
                        observedHeaders[headerName] = operationMessage.GetHeader("X-Observed-" + headerName);
                    }

                    observedHeaders["Accept"] = operationMessage.GetHeader("X-Observed-Accept");
                    observedHeaders["X-MS-CORRELATION-ID"] =
                        operationMessage.GetHeader("X-Observed-X-MS-CORRELATION-ID");
                    observedHeaders["X-Control-Header"] =
                        operationMessage.GetHeader("X-Observed-X-Control-Header");
                }
            }

            Assert.Equal(requestContextHeaders.Length + 3, observedHeaders.Count);
            return observedHeaders;
        }

        private static string GetOuterHeaderValue(string headerName)
        {
            return headerName switch
            {
                "Authorization" => "Bearer outer-user",
                "Cookie" => "session=outer",
                "Proxy-Authorization" => "Basic outer-proxy",
                "X-MS-Client-Principal" => "outer-principal",
                "X-MS-API-ROLE" => "outer-role",
                "X-Forwarded-For" => "203.0.113.10",
                "X-MS-Client-Principal-Id" => "outer-principal-id",
                "X-MS-TOKEN-AAD-ID-TOKEN" => "outer-aad-token",
                "X-MS-TOKEN-GOOGLE-ACCESS-TOKEN" => "outer-google-token",
                _ => throw new InvalidDataException("Unknown request context header."),
            };
        }

        private static HttpContent CreateMultipartAuthenticationHeaderBatchContent()
        {
            const string boundary = "batch_unbuffered_authentication_headers";
            var content = new StringContent(
                $@"--{boundary}
Content-Type: application/http
Content-Transfer-Encoding: binary

GET http://localhost/UnbufferedBatch/DefaultBatchCustomers(1) HTTP/1.1
Host: localhost
Authorization: Bearer inner-admin
Cookie: session=inner
Proxy-Authorization: Basic inner-proxy
X-MS-Client-Principal: inner-principal
X-MS-API-ROLE: inner-role
X-Forwarded-For: 198.51.100.99
X-MS-Client-Principal-Id: inner-principal-id
X-MS-TOKEN-AAD-ID-TOKEN: inner-aad-token
x-Ms-ToKeN-GoOgLe-AcCeSs-ToKeN: inner-google-token
X-MS-CORRELATION-ID: inner-correlation
X-Control-Header: inner-control
Accept: application/json


--{boundary}--");
            content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/mixed;boundary={boundary}");
            return content;
        }

        private static HttpContent CreateJsonAuthenticationHeaderBatchContent()
        {
            var content = new StringContent(
                @"{
  ""requests"": [
    {
      ""id"": ""1"",
      ""method"": ""GET"",
      ""url"": ""http://localhost/UnbufferedBatch/DefaultBatchCustomers(1)"",
      ""headers"": {
        ""Authorization"": ""Bearer inner-admin"",
        ""Cookie"": ""session=inner"",
        ""Proxy-Authorization"": ""Basic inner-proxy"",
        ""X-MS-Client-Principal"": ""inner-principal"",
        ""X-MS-API-ROLE"": ""inner-role"",
        ""X-Forwarded-For"": ""198.51.100.99"",
        ""X-MS-Client-Principal-Id"": ""inner-principal-id"",
        ""X-MS-TOKEN-AAD-ID-TOKEN"": ""inner-aad-token"",
        ""x-Ms-ToKeN-GoOgLe-AcCeSs-ToKeN"": ""inner-google-token"",
        ""X-MS-CORRELATION-ID"": ""inner-correlation"",
        ""X-Control-Header"": ""inner-control"",
        ""Accept"": ""application/json""
      }
    }
  ]
}");
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
            return content;
        }

        [Fact]
        public async Task CanHandleAbsoluteAndRelativeUrls()
        {
            // Arrange
            HttpClient client = CreateClient();
            string requestUri = "UnbufferedBatch/$batch";

            string host = client.BaseAddress.Host;
            string relativeToServiceRootUri = "DefaultBatchCustomers";
            string relativeToHostUri = "/UnbufferedBatch/DefaultBatchCustomers";
            string absoluteUri = "http://localhost/UnbufferedBatch/DefaultBatchCustomers";

            // Act
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("multipart/mixed"));
            HttpContent content = new StringContent(@"
--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: multipart/mixed; boundary=changeset_6c67825c-8938-4f11-af6b-a25861ee53cc

--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc
Content-Type: application/http
Content-Transfer-Encoding: binary
Content-ID: 2

POST " + relativeToServiceRootUri + @" HTTP/1.1
OData-Version: 4.0;NetFx
OData-MaxVersion: 4.0;NetFx
Content-Type: application/json;odata.metadata=minimal
Accept: application/json;odata.metadata=minimal
Accept-Charset: UTF-8

{'Id':11,'Name':'MyName11'}
--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc
Content-Type: application/http
Content-Transfer-Encoding: binary
Content-ID: 3

POST " + relativeToHostUri + @" HTTP/1.1
Host: " + host + @"
OData-Version: 4.0;NetFx
OData-MaxVersion: 4.0;NetFx
Accept: application/json;odata.metadata=minimal
Accept-Charset: UTF-8
Content-Type: application/json;odata.metadata=minimal

{'Id':12,'Name':'MyName12'}
--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc
Content-Type: application/http
Content-Transfer-Encoding: binary
Content-ID: 4

POST " + absoluteUri + @" HTTP/1.1
OData-Version: 4.0;NetFx
OData-MaxVersion: 4.0;NetFx
Accept: application/json;odata.metadata=minimal
Accept-Charset: UTF-8
Content-Type: application/json;odata.metadata=minimal

{'Id':13,'Name':'MyName13'}
--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc--
--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0--
");
            // string b = await content.ReadAsStringAsync();
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/mixed; boundary=batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0");
            request.Content = content;
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            //string a = await response.Content.ReadAsStringAsync();

            var stream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage odataResponseMessage = new ODataMessageWrapper(stream, response.Content.Headers);
            int subResponseCount = 0;
            using (var messageReader = new ODataMessageReader(odataResponseMessage, new ODataMessageReaderSettings(), edmModel))
            {
                var batchReader = messageReader.CreateODataBatchReader();
                while (batchReader.Read())
                {
                    switch (batchReader.State)
                    {
                        case ODataBatchReaderState.Operation:
                            var operationMessage = batchReader.CreateOperationResponseMessage();
                            subResponseCount++;
                            Assert.Equal(201, operationMessage.StatusCode);
                            break;
                    }
                }
            }

            Assert.Equal(3, subResponseCount);
        }

        [Fact]
        public async Task CanHandleAutomicityGroupRequestsAndUngroupedRequest_JsonBatch()
        {
            // Arrange
            HttpClient client = CreateClient();

            string requestUri = "UnbufferedBatch/$batch";
            string absoluteUri = "http://localhost/UnbufferedBatch/DefaultBatchCustomers";

            // Act
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json"));
            HttpContent content = new StringContent(@"
        {
            ""requests"": [{
                    ""id"": ""1"",
                    ""atomicityGroup"": ""f7de7314-2f3d-4422-b840-ada6d6de0f18"",
                    ""method"": ""POST"",
                    ""url"": """ + absoluteUri + @""",
                    ""headers"": {
                        ""OData-Version"": ""4.0"",
                        ""Content-Type"": ""application/json;odata.metadata=minimal"",
                        ""Accept"": ""application/json;odata.metadata=minimal""
                    },
                    ""body"": {
                        ""Id"":11,
                        ""Name"":""CreatedByJsonBatch_11""
                    }
                }, {
                    ""id"": ""2"",
                    ""atomicityGroup"": ""f7de7314-2f3d-4422-b840-ada6d6de0f18"",
                    ""method"": ""POST"",
                    ""url"": """ + absoluteUri + @""",
                    ""headers"": {
                        ""OData-Version"": ""4.0"",
                        ""Content-Type"": ""application/json;odata.metadata=minimal"",
                        ""Accept"": ""application/json;odata.metadata=minimal""
                    },
                    ""body"": {
                        ""Id"":12,
                        ""Name"":""CreatedByJsonBatch_12""
                    }
                }, {
                    ""id"": ""3"",
                    ""method"": ""POST"",
                    ""url"": """ + absoluteUri + @""",
                    ""headers"": {
                        ""OData-Version"": ""4.0"",
                        ""Content-Type"": ""application/json;odata.metadata=minimal"",
                        ""Accept"": ""application/json;odata.metadata=minimal""
                    },
                    ""body"": {
                        ""Id"":13,
                        ""Name"":""CreatedByJsonBatch_3""
                    }
                }
            ]
        }");
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
            request.Content = content;
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var stream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage odataResponseMessage = new ODataMessageWrapper(stream, response.Content.Headers);
            int subResponseCount = 0;
            using (var messageReader = new ODataMessageReader(odataResponseMessage, new ODataMessageReaderSettings(), edmModel))
            {
                var batchReader = messageReader.CreateODataBatchReader();
                while (batchReader.Read())
                {
                    switch (batchReader.State)
                    {
                        case ODataBatchReaderState.Operation:
                            var operationMessage = batchReader.CreateOperationResponseMessage();
                            subResponseCount++;
                            Assert.Equal(201, operationMessage.StatusCode);
                            break;
                    }
                }
            }

            Assert.Equal(3, subResponseCount);
        }

        [Fact]
        public async Task CanNotContinueOnErrorWhenHeaderNotSet()
        {
            // Arrange
            HttpClient client = CreateClient();
            var requestUri = "UnbufferedBatch/$batch";
            string absoluteUri = "http://localhost/UnbufferedBatch/DefaultBatchCustomers";
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("multipart/mixed"));
            HttpContent content = new StringContent(
@"--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: application/http
Content-Transfer-Encoding: binary

GET " + absoluteUri + @"(0) HTTP/1.1

--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: application/http
Content-Transfer-Encoding: binary

GET " + absoluteUri + @"(-1) HTTP/1.1

--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: application/http
Content-Transfer-Encoding: binary

GET " + absoluteUri + @"(1) HTTP/1.1

--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0--
");
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/mixed; boundary=batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0");
            request.Content = content;

            // Act
            HttpResponseMessage response = await client.SendAsync(request);
            var stream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage odataResponseMessage = new ODataMessageWrapper(stream, response.Content.Headers);
            int subResponseCount = 0;

            // Assert
            using (var messageReader = new ODataMessageReader(odataResponseMessage, new ODataMessageReaderSettings(), edmModel))
            {
                var batchReader = messageReader.CreateODataBatchReader();
                while (batchReader.Read())
                {
                    switch (batchReader.State)
                    {
                        case ODataBatchReaderState.Operation:
                            var operationMessage = batchReader.CreateOperationResponseMessage();
                            subResponseCount++;
                            if (subResponseCount == 2)
                            {
                                Assert.Equal(400, operationMessage.StatusCode);
                            }
                            else
                            {
                                Assert.Equal(200, operationMessage.StatusCode);
                            }
                            break;
                    }
                }
            }
            Assert.Equal(2, subResponseCount);
        }

        [Fact]
        public async Task CanContinueOnErrorWhenHeaderSet()
        {
            // Arrange
            HttpClient client = CreateClient();
            var requestUri = "UnbufferedBatch/$batch";
            string absoluteUri = "http://localhost/UnbufferedBatch/DefaultBatchCustomers";
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("multipart/mixed"));
            request.Headers.Add("prefer", "odata.continue-on-error");
            HttpContent content = new StringContent(
@"--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: application/http
Content-Transfer-Encoding: binary

GET " + absoluteUri + @"(0) HTTP/1.1

--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: application/http
Content-Transfer-Encoding: binary

GET " + absoluteUri + @"(-1) HTTP/1.1

--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: application/http
Content-Transfer-Encoding: binary

GET " + absoluteUri + @"(1) HTTP/1.1

--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0--
");
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/mixed; boundary=batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0");
            request.Content = content;

            // Act
            HttpResponseMessage response = await client.SendAsync(request);
            var stream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage odataResponseMessage = new ODataMessageWrapper(stream, response.Content.Headers);
            int subResponseCount = 0;

            // Assert
            using (var messageReader = new ODataMessageReader(odataResponseMessage, new ODataMessageReaderSettings(), edmModel))
            {
                var batchReader = messageReader.CreateODataBatchReader();
                while (batchReader.Read())
                {
                    switch (batchReader.State)
                    {
                        case ODataBatchReaderState.Operation:
                            var operationMessage = batchReader.CreateOperationResponseMessage();
                            subResponseCount++;
                            if (subResponseCount == 2)
                            {
                                Assert.Equal(400, operationMessage.StatusCode);
                            }
                            else
                            {
                                Assert.Equal(200, operationMessage.StatusCode);
                            }
                            break;
                    }
                }
            }
            Assert.Equal(3, subResponseCount);
        }

        [Fact]
        public async Task CanHandleContentIDInRelativeUrl()
        {
            // Arrange
            HttpClient client = CreateClient();
            string requestUri = "UnbufferedBatch/$batch";

            string defaultBatchCustomersAbsoluteUri = "http://localhost/UnbufferedBatch/DefaultBatchCustomers";
            string defaultBatchOrdersAbsoluteUri = "http://localhost/UnbufferedBatch/DefaultBatchOrders";

            // Act
            HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("multipart/mixed"));
            HttpContent content = new StringContent(@"
--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0
Content-Type: multipart/mixed; boundary=changeset_6c67825c-8938-4f11-af6b-a25861ee53cc

--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc
Content-Type: application/http
Content-Transfer-Encoding: binary
Content-ID: 1

POST " + defaultBatchCustomersAbsoluteUri + @" HTTP/1.1
OData-Version: 4.0;NetFx
OData-MaxVersion: 4.0;NetFx
Content-Type: application/json;odata.metadata=minimal
Accept: application/json;odata.metadata=minimal
Accept-Charset: UTF-8

{'Id':13,'Name':'Customer 13'}
--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc
Content-Type: application/http
Content-Transfer-Encoding: binary
Content-ID: 2

POST " + defaultBatchOrdersAbsoluteUri + @" HTTP/1.1
OData-Version: 4.0;NetFx
OData-MaxVersion: 4.0;NetFx
Accept: application/json;odata.metadata=minimal
Accept-Charset: UTF-8
Content-Type: application/json;odata.metadata=minimal

{'Id':13}
--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc
Content-Type: application/http
Content-Transfer-Encoding: binary
Content-ID: 3

POST $1/Orders/$ref HTTP/1.1
OData-Version: 4.0;NetFx
OData-MaxVersion: 4.0;NetFx
Accept: application/json;odata.metadata=minimal
Accept-Charset: UTF-8
Content-Type: application/json;odata.metadata=minimal

{'@odata.id':'$2'}
--changeset_6c67825c-8938-4f11-af6b-a25861ee53cc--
--batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0--
");
            // string b = await content.ReadAsStringAsync();
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/mixed; boundary=batch_abbe2e6f-e45b-4458-9555-5fc70e3aebe0");
            request.Content = content;
            HttpResponseMessage response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var stream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage odataResponseMessage = new ODataMessageWrapper(stream, response.Content.Headers);
            int subResponseCount = 0;
            using (var messageReader = new ODataMessageReader(odataResponseMessage, new ODataMessageReaderSettings(), edmModel))
            {
                var batchReader = messageReader.CreateODataBatchReader();
                var subResponseStatusCodes = new int[] { 201, 201, 204 /*CreateRef*/ };

                while (batchReader.Read())
                {
                    switch (batchReader.State)
                    {
                        case ODataBatchReaderState.Operation:
                            var operationMessage = batchReader.CreateOperationResponseMessage();
                            var subResponseStatusCode = subResponseCount < subResponseStatusCodes.Length ? subResponseStatusCodes[subResponseCount] : 201;

                            subResponseCount++;
                            Assert.Equal(subResponseStatusCode, operationMessage.StatusCode);
                            break;
                    }
                }
            }

            Assert.Equal(3, subResponseCount);
        }

        [Fact]
        public async Task CanHandleReferencingOfRequestsNotSharingAutomicityGroup()
        {
            // Arrange
            var client = CreateClient();

            var requestUri = "UnbufferedBatch/$batch";
            var defaultBatchCustomersRelativeUri = "DefaultBatchCustomers";
            var defaultBatchOrdersRelativeUri = "DefaultBatchOrders";

            // Act
            var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json"));
            HttpContent content = new StringContent(@"
        {
            ""requests"": [{
                    ""id"": ""1"",
                    ""method"": ""POST"",
                    ""url"": """ + defaultBatchCustomersRelativeUri + @""",
                    ""headers"": {
                        ""OData-Version"": ""4.0"",
                        ""Content-Type"": ""application/json;odata.metadata=minimal"",
                        ""Accept"": ""application/json;odata.metadata=minimal""
                    },
                    ""body"": {
                        ""Id"":7,
                        ""Name"":""Customer 7""
                    }
                }, {
                    ""id"": ""2"",
                    ""dependsOn"": [""1""],
                    ""method"": ""POST"",
                    ""url"": """ + defaultBatchOrdersRelativeUri + @""",
                    ""headers"": {
                        ""OData-Version"": ""4.0"",
                        ""Content-Type"": ""application/json;odata.metadata=minimal"",
                        ""Accept"": ""application/json;odata.metadata=minimal""
                    },
                    ""body"": {
                        ""Id"":7
                    }
                }, {
                    ""id"": ""3"",
                    ""dependsOn"": [""1"", ""2""],
                    ""method"": ""POST"",
                    ""url"": ""$1/Orders/$ref"",
                    ""headers"": {
                        ""OData-Version"": ""4.0"",
                        ""Content-Type"": ""application/json;odata.metadata=minimal"",
                        ""Accept"": ""application/json;odata.metadata=minimal""
                    },
                    ""body"": {
                        ""@odata.id"":""$2""
                    }
                }
            ]
        }");
            content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json");
            request.Content = content;
            var response = await client.SendAsync(request);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var stream = await response.Content.ReadAsStreamAsync();
            IODataResponseMessage odataResponseMessage = new ODataMessageWrapper(stream, response.Content.Headers);
            int subResponseCount = 0;
            using (var messageReader = new ODataMessageReader(odataResponseMessage, new ODataMessageReaderSettings(), edmModel))
            {
                var batchReader = messageReader.CreateODataBatchReader();
                var subResponseStatusCodes = new int[] { 201, 201, 204 /*CreateRef*/ };

                while (batchReader.Read())
                {
                    switch (batchReader.State)
                    {
                        case ODataBatchReaderState.Operation:
                            var operationMessage = batchReader.CreateOperationResponseMessage();
                            var subResponseStatusCode = subResponseCount < subResponseStatusCodes.Length ? subResponseStatusCodes[subResponseCount] : 201;

                            subResponseCount++;
                            Assert.Equal(subResponseStatusCode, operationMessage.StatusCode);
                            break;
                    }
                }
            }

            Assert.Equal(3, subResponseCount);
        }
    }
}
