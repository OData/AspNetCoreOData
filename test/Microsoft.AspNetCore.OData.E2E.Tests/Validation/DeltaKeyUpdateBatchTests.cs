//-----------------------------------------------------------------------------
// <copyright file="DeltaKeyUpdateBatchTests.cs" company=".NET Foundation">
//      Copyright (c) .NET Foundation and Contributors. All rights reserved.
//      See License.txt in the project root for license information.
// </copyright>
//------------------------------------------------------------------------------

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.OData.E2E.Tests.Commons;
using Microsoft.OData;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Microsoft.AspNetCore.OData.E2E.Tests.Validation;

public partial class DeltaKeyUpdateTests
{
    [Theory]
    [InlineData("application/json", "DeltaKeyCustomers", "omitted")]
    [InlineData("application/json", "DeltaKeyCustomers", "matching")]
    [InlineData("application/json", "DeltaKeyCustomers", "differing")]
    [InlineData("application/json", "DeltaKeyCustomers", "partial")]
    [InlineData("application/json", "DeltaKeyCustomers", "inferred")]
    [InlineData("multipart/mixed", "DeltaKeyCustomers", "omitted")]
    [InlineData("multipart/mixed", "DeltaKeyCustomers", "matching")]
    [InlineData("multipart/mixed", "DeltaKeyCustomers", "differing")]
    [InlineData("multipart/mixed", "DeltaKeyCustomers", "partial")]
    [InlineData("multipart/mixed", "DeltaKeyCustomers", "inferred")]
    [InlineData("application/json", "DeltaKeyDetachedCustomers", "omitted")]
    [InlineData("application/json", "DeltaKeyDetachedCustomers", "matching")]
    [InlineData("application/json", "DeltaKeyDetachedCustomers", "differing")]
    [InlineData("application/json", "DeltaKeyDetachedCustomers", "partial")]
    [InlineData("application/json", "DeltaKeyDetachedCustomers", "inferred")]
    [InlineData("multipart/mixed", "DeltaKeyDetachedCustomers", "omitted")]
    [InlineData("multipart/mixed", "DeltaKeyDetachedCustomers", "matching")]
    [InlineData("multipart/mixed", "DeltaKeyDetachedCustomers", "differing")]
    [InlineData("multipart/mixed", "DeltaKeyDetachedCustomers", "partial")]
    [InlineData("multipart/mixed", "DeltaKeyDetachedCustomers", "inferred")]
    [InlineData("application/json", "DeltaKeyPostDeltaCustomers", "omitted")]
    [InlineData("application/json", "DeltaKeyPostDeltaCustomers", "matching")]
    [InlineData("application/json", "DeltaKeyPostDeltaCustomers", "differing")]
    [InlineData("application/json", "DeltaKeyPostDeltaCustomers", "partial")]
    [InlineData("application/json", "DeltaKeyPostDeltaCustomers", "inferred")]
    [InlineData("multipart/mixed", "DeltaKeyPostDeltaCustomers", "omitted")]
    [InlineData("multipart/mixed", "DeltaKeyPostDeltaCustomers", "matching")]
    [InlineData("multipart/mixed", "DeltaKeyPostDeltaCustomers", "differing")]
    [InlineData("multipart/mixed", "DeltaKeyPostDeltaCustomers", "partial")]
    [InlineData("multipart/mixed", "DeltaKeyPostDeltaCustomers", "inferred")]
    public async Task Batch_MixedMethodsPreserveSimpleAndCompositeIdentity(string format, string postEntitySet, string keys)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        string entitySet = postEntitySet == "DeltaKeyPostDeltaCustomers" ? "DeltaKeyCustomers" : postEntitySet;
        var patch = JObject.Parse("{\"Name\":\"Patched\"}");
        var put = JObject.Parse("{\"Name\":\"Replaced\"}");
        var patchLine = JObject.Parse("{\"Note\":\"Patched line\"}");
        var putLine = JObject.Parse("{\"Note\":\"Replaced line\"}");
        if (keys == "inferred")
        {
            patch.AddFirst(new JProperty("@odata.id", $"{entitySet}(2)"));
            put.AddFirst(new JProperty("@odata.id", $"{entitySet}(1)"));
            patchLine.AddFirst(new JProperty("@odata.id", "DeltaKeyOrderLines(LineNo=2,OrderId=2)"));
            putLine.AddFirst(new JProperty("@odata.id", "DeltaKeyOrderLines(LineNo=1,OrderId=1)"));
            Assert.Equal("@odata.id", patch.Properties().First().Name);
            Assert.Equal("@odata.id", put.Properties().First().Name);
            Assert.Equal("@odata.id", patchLine.Properties().First().Name);
            Assert.Equal("@odata.id", putLine.Properties().First().Name);
        }
        else if (keys != "omitted")
        {
            patch["Id"] = keys == "matching" ? 1 : 2;
            put["Id"] = keys == "matching" ? 2 : 1;
            patchLine["OrderId"] = keys == "matching" ? 1 : 2;
            putLine["OrderId"] = keys == "matching" ? 2 : 1;
            if (keys != "partial")
            {
                patchLine["LineNo"] = keys == "matching" ? 1 : 2;
                putLine["LineNo"] = keys == "matching" ? 2 : 1;
            }
        }

        var original = JObject.Parse("{\"Id\":1,\"Name\":\"Original\",\"Price\":10}");
        var patched = JObject.Parse("{\"Id\":1,\"Name\":\"Patched\",\"Price\":10}");
        var replaced = JObject.Parse("{\"Id\":2,\"Name\":\"Replaced\",\"Price\":0}");
        var created = JObject.Parse("{\"Id\":3,\"Name\":\"Created\",\"Price\":30}");
        var createdAfterUpdates = JObject.Parse("{\"Id\":4,\"Name\":\"Created after updates\",\"Price\":40}");
        var patchedLine = JObject.Parse("{\"OrderId\":1,\"LineNo\":1,\"Note\":\"Patched line\"}");
        var replacedLine = JObject.Parse("{\"OrderId\":2,\"LineNo\":2,\"Note\":\"Replaced line\"}");
        var operations = new (string Method, string Url, JObject Body, int Status, JObject Expected)[]
        {
            ("GET", $"{entitySet}(1)", null, 200, original),
            ("POST", postEntitySet, created, 201, created),
            ("PATCH", $"{entitySet}(1)", patch, 200, patched),
            ("PUT", $"{entitySet}(2)", put, 200, replaced),
            ("POST", postEntitySet, createdAfterUpdates, 201, createdAfterUpdates),
            ("PATCH", "DeltaKeyOrderLines(LineNo=1,OrderId=1)", patchLine, 200, patchedLine),
            ("PUT", "DeltaKeyOrderLines(LineNo=2,OrderId=2)", putLine, 200, replacedLine),
            ("GET", $"{entitySet}(1)", null, 200, patched),
            ("GET", $"{entitySet}(2)", null, 200, replaced),
            ("GET", $"{entitySet}(3)", null, 200, created),
            ("GET", $"{entitySet}(4)", null, 200, createdAfterUpdates),
            ("GET", "DeltaKeyOrderLines(LineNo=1,OrderId=1)", null, 200, patchedLine),
            ("GET", "DeltaKeyOrderLines(LineNo=2,OrderId=2)", null, 200, replacedLine)
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "odata/$batch");
        request.Headers.Accept.ParseAdd(format);
        if (format == "application/json")
        {
            var requests = new JArray();
            for (int index = 0; index < operations.Length; index++)
            {
                var operation = operations[index];
                var item = new JObject { ["id"] = (index + 1).ToString(), ["method"] = operation.Method, ["url"] = operation.Url, ["headers"] = new JObject { ["Content-Type"] = "application/json", ["Accept"] = "application/json" } };
                if (operation.Body != null)
                {
                    item["atomicityGroup"] = "updates";
                    item["body"] = operation.Body;
                }
                else if (index > 0)
                {
                    item["dependsOn"] = new JArray("updates");
                }

                requests.Add(item);
            }

            request.Content = new StringContent(new JObject { ["requests"] = requests }.ToString(), Encoding.UTF8, format);
        }
        else
        {
            var batch = new MultipartContent("mixed", "batch_delta_keys");
            var changeset = new MultipartContent("mixed", "changeset_delta_keys");
            bool changesetAdded = false;
            for (int index = 0; index < operations.Length; index++)
            {
                var operation = operations[index];
                var part = new StringContent($"{operation.Method} http://localhost/odata/{operation.Url} HTTP/1.1\r\nAccept: application/json\r\nContent-Type: application/json\r\n\r\n{operation.Body?.ToString(Formatting.None)}", Encoding.UTF8);
                part.Headers.ContentType = new MediaTypeHeaderValue("application/http");
                part.Headers.Add("Content-Transfer-Encoding", "binary");
                part.Headers.Add("Content-ID", (index + 1).ToString());
                if (operation.Method == "GET")
                {
                    batch.Add(part);
                }
                else
                {
                    if (!changesetAdded)
                    {
                        batch.Add(changeset);
                        changesetAdded = true;
                    }

                    changeset.Add(part);
                }
            }

            request.Content = batch;
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var responses = new List<(int Status, JObject Body)>();
        IODataResponseMessage responseMessage = new ODataMessageWrapper(await response.Content.ReadAsStreamAsync(), response.Content.Headers);
        using (var messageReader = new ODataMessageReader(responseMessage, new ODataMessageReaderSettings()))
        {
            var batchReader = messageReader.CreateODataBatchReader();
            while (batchReader.Read())
            {
                if (batchReader.State == ODataBatchReaderState.Operation)
                {
                    var operation = batchReader.CreateOperationResponseMessage();
                    Assert.True(responses.Count < operations.Length, "The batch returned an unexpected extra subresponse.");
                    var expected = operations[responses.Count];
                    Assert.True(operation.StatusCode == expected.Status, $"{expected.Method} {expected.Url}: expected {expected.Status}, received {operation.StatusCode}.");
                    using var bodyReader = new StreamReader(operation.GetStream());
                    responses.Add((operation.StatusCode, JObject.Parse(await bodyReader.ReadToEndAsync())));
                }
            }
        }

        Assert.Equal(operations.Length, responses.Count);
        for (int index = 0; index < operations.Length; index++)
        {
            foreach (var property in operations[index].Expected.Properties())
            {
                Assert.True(JToken.DeepEquals(property.Value, responses[index].Body[property.Name]), $"Operation {index + 1} ({operations[index].Method} {operations[index].Url}): {responses[index].Body}");
            }
        }

        using var customersResponse = await client.GetAsync($"odata/{entitySet}");
        Assert.Equal(HttpStatusCode.OK, customersResponse.StatusCode);
        var customers = (JArray)JObject.Parse(await customersResponse.Content.ReadAsStringAsync())["value"];
        Assert.Equal(4, customers.Count);
        foreach (var expected in new[] { patched, replaced, created, createdAfterUpdates })
        {
            var stored = Assert.Single(customers.Where(customer => (int)customer["Id"] == (int)expected["Id"]));
            Assert.Equal((string)expected["Name"], (string)stored["Name"]);
            Assert.Equal((int)expected["Price"], (int)stored["Price"]);
        }

        using var linesResponse = await client.GetAsync("odata/DeltaKeyOrderLines");
        Assert.Equal(HttpStatusCode.OK, linesResponse.StatusCode);
        var lines = (JArray)JObject.Parse(await linesResponse.Content.ReadAsStringAsync())["value"];
        Assert.Equal(2, lines.Count);
        foreach (var expected in new[] { patchedLine, replacedLine })
        {
            var stored = Assert.Single(lines.Where(line => (int)line["OrderId"] == (int)expected["OrderId"] && (int)line["LineNo"] == (int)expected["LineNo"]));
            Assert.Equal((string)expected["Note"], (string)stored["Note"]);
        }
    }

    [Theory]
    [InlineData("application/json", "DeltaKeyCustomers")]
    [InlineData("multipart/mixed", "DeltaKeyCustomers")]
    [InlineData("application/json", "DeltaKeyDetachedCustomers")]
    [InlineData("multipart/mixed", "DeltaKeyDetachedCustomers")]
    public async Task Batch_ContentIdUpdatesPreserveCreatedIdentity(string format, string entitySet)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        var created = JObject.Parse("{\"Id\":3,\"Name\":\"Created\",\"Price\":30}");
        var replaced = JObject.Parse("{\"Id\":3,\"Name\":\"Replaced\",\"Price\":0}");
        var patched = JObject.Parse("{\"Id\":3,\"Name\":\"Patched\",\"Price\":35}");
        var createdAfterUpdates = JObject.Parse("{\"Id\":4,\"Name\":\"Created after updates\",\"Price\":40}");
        var other = JObject.Parse("{\"Id\":2,\"Name\":\"Other\",\"Price\":20}");
        var operations = new (string Method, string Url, JObject Body, int Status, JObject Expected)[]
        {
            ("POST", entitySet, created, 201, created),
            ("PUT", "$1", JObject.Parse("{\"Id\":2,\"Name\":\"Replaced\"}"), 200, replaced),
            ("PATCH", "$1", JObject.Parse($"{{\"@odata.id\":\"{entitySet}(2)\",\"Name\":\"Patched\",\"Price\":35}}"), 200, patched),
            ("POST", entitySet, createdAfterUpdates, 201, createdAfterUpdates),
            ("GET", $"{entitySet}(3)", null, 200, patched),
            ("GET", $"{entitySet}(4)", null, 200, createdAfterUpdates),
            ("GET", $"{entitySet}(2)", null, 200, other)
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "odata/$batch");
        request.Headers.Accept.ParseAdd(format);
        if (format == "application/json")
        {
            var requests = new JArray();
            for (int index = 0; index < operations.Length; index++)
            {
                var operation = operations[index];
                var item = new JObject { ["id"] = (index + 1).ToString(), ["method"] = operation.Method, ["url"] = operation.Url, ["headers"] = new JObject { ["Content-Type"] = "application/json", ["Accept"] = "application/json" } };
                if (operation.Body != null)
                {
                    item["atomicityGroup"] = "updates";
                    item["body"] = operation.Body;
                    if (index > 0)
                    {
                        item["dependsOn"] = index == 2 ? new JArray("1", "2") : new JArray("1");
                    }
                }
                else
                {
                    item["dependsOn"] = new JArray("updates");
                }

                requests.Add(item);
            }

            request.Content = new StringContent(new JObject { ["requests"] = requests }.ToString(), Encoding.UTF8, format);
        }
        else
        {
            var batch = new MultipartContent("mixed", "batch_delta_keys");
            var changeset = new MultipartContent("mixed", "changeset_delta_keys");
            batch.Add(changeset);
            for (int index = 0; index < operations.Length; index++)
            {
                var operation = operations[index];
                string url = operation.Url.StartsWith("$") ? operation.Url : $"http://localhost/odata/{operation.Url}";
                var part = new StringContent($"{operation.Method} {url} HTTP/1.1\r\nAccept: application/json\r\nContent-Type: application/json\r\n\r\n{operation.Body?.ToString(Formatting.None)}", Encoding.UTF8);
                part.Headers.ContentType = new MediaTypeHeaderValue("application/http");
                part.Headers.Add("Content-Transfer-Encoding", "binary");
                part.Headers.Add("Content-ID", (index + 1).ToString());
                if (operation.Method == "GET")
                {
                    batch.Add(part);
                }
                else
                {
                    changeset.Add(part);
                }
            }

            request.Content = batch;
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var responses = new List<(int Status, string Location, JObject Body)>();
        IODataResponseMessage responseMessage = new ODataMessageWrapper(await response.Content.ReadAsStreamAsync(), response.Content.Headers);
        using (var messageReader = new ODataMessageReader(responseMessage, new ODataMessageReaderSettings()))
        {
            var batchReader = messageReader.CreateODataBatchReader();
            while (batchReader.Read())
            {
                if (batchReader.State == ODataBatchReaderState.Operation)
                {
                    var operation = batchReader.CreateOperationResponseMessage();
                    Assert.True(responses.Count < operations.Length, "The batch returned an unexpected extra subresponse.");
                    var expected = operations[responses.Count];
                    Assert.True(operation.StatusCode == expected.Status, $"{expected.Method} {expected.Url}: expected {expected.Status}, received {operation.StatusCode}.");
                    using var bodyReader = new StreamReader(operation.GetStream());
                    responses.Add((operation.StatusCode, operation.GetHeader("Location"), JObject.Parse(await bodyReader.ReadToEndAsync())));
                }
            }
        }

        Assert.Equal(operations.Length, responses.Count);
        Assert.Equal($"http://localhost/odata/{entitySet}(3)", responses[0].Location);
        Assert.Equal($"http://localhost/odata/{entitySet}(4)", responses[3].Location);
        for (int index = 0; index < operations.Length; index++)
        {
            foreach (var property in operations[index].Expected.Properties())
            {
                Assert.True(JToken.DeepEquals(property.Value, responses[index].Body[property.Name]), $"Operation {index + 1} ({operations[index].Method} {operations[index].Url}): {responses[index].Body}");
            }
        }

        using var storedResponse = await client.GetAsync($"odata/{entitySet}");
        Assert.Equal(HttpStatusCode.OK, storedResponse.StatusCode);
        var customers = (JArray)JObject.Parse(await storedResponse.Content.ReadAsStringAsync())["value"];
        Assert.Equal(4, customers.Count);
        foreach (var expected in new[] { JObject.Parse("{\"Id\":1,\"Name\":\"Original\",\"Price\":10}"), other, patched, createdAfterUpdates })
        {
            var stored = Assert.Single(customers.Where(customer => (int)customer["Id"] == (int)expected["Id"]));
            Assert.Equal((string)expected["Name"], (string)stored["Name"]);
            Assert.Equal((int)expected["Price"], (int)stored["Price"]);
        }
    }

    [Theory]
    [InlineData("application/json", "PATCH", "{\"Id\":null,\"Name\":\"Invalid\"}", false)]
    [InlineData("application/json", "PATCH", "{\"Id\":null,\"Name\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":null,\"Name\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":null,\"Name\":\"Invalid\"}", true)]
    [InlineData("application/json", "PUT", "{\"Id\":null,\"Name\":\"Invalid\"}", false)]
    [InlineData("application/json", "PUT", "{\"Id\":null,\"Name\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":null,\"Name\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":null,\"Name\":\"Invalid\"}", true)]
    [InlineData("application/json", "PATCH", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", false)]
    [InlineData("application/json", "PATCH", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", true)]
    [InlineData("application/json", "PUT", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", false)]
    [InlineData("application/json", "PUT", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":\"invalid\",\"Name\":\"Invalid\"}", true)]
    [InlineData("application/json", "PATCH", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", false)]
    [InlineData("application/json", "PATCH", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", true)]
    [InlineData("application/json", "PUT", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", false)]
    [InlineData("application/json", "PUT", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":2147483648,\"Name\":\"Invalid\"}", true)]
    [InlineData("application/json", "PATCH", "{\"Id\":2,\"Unknown\":\"Invalid\"}", false)]
    [InlineData("application/json", "PATCH", "{\"Id\":2,\"Unknown\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":2,\"Unknown\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PATCH", "{\"Id\":2,\"Unknown\":\"Invalid\"}", true)]
    [InlineData("application/json", "PUT", "{\"Id\":2,\"Unknown\":\"Invalid\"}", false)]
    [InlineData("application/json", "PUT", "{\"Id\":2,\"Unknown\":\"Invalid\"}", true)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":2,\"Unknown\":\"Invalid\"}", false)]
    [InlineData("multipart/mixed", "PUT", "{\"Id\":2,\"Unknown\":\"Invalid\"}", true)]
    public async Task Batch_InvalidUpdateDoesNotMutateEntitiesAndHonorsContinueOnError(string format, string method, string payload, bool continueOnError)
    {
        using var client = CreateClient();
        using var reset = await client.PostAsync("delta-key-updates/reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        var original = JObject.Parse("{\"Id\":1,\"Name\":\"Original\",\"Price\":10}");
        var createdBeforeError = JObject.Parse("{\"Id\":4,\"Name\":\"Created before error\",\"Price\":40}");
        var created = JObject.Parse("{\"Id\":3,\"Name\":\"Created after error\",\"Price\":30}");
        var patched = JObject.Parse("{\"Id\":2,\"Name\":\"Patched after error\",\"Price\":25}");
        var operations = new (string Method, string Url, JObject Body, int Status, JObject Expected)[]
        {
            ("GET", "DeltaKeyDetachedCustomers(1)", null, 200, original),
            ("POST", "DeltaKeyDetachedCustomers", createdBeforeError, 201, createdBeforeError),
            (method, "DeltaKeyDetachedCustomers(1)", JObject.Parse(payload), 400, null),
            ("POST", "DeltaKeyDetachedCustomers", created, 201, created),
            ("PATCH", "DeltaKeyDetachedCustomers(2)", JObject.Parse("{\"Id\":1,\"Name\":\"Patched after error\",\"Price\":25}"), 200, patched),
            ("GET", "DeltaKeyDetachedCustomers(1)", null, 200, original),
            ("GET", "DeltaKeyDetachedCustomers(2)", null, 200, patched),
            ("GET", "DeltaKeyDetachedCustomers(3)", null, 200, created)
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "odata/$batch");
        request.Headers.Accept.ParseAdd(format);
        if (continueOnError)
        {
            request.Headers.Add("Prefer", "odata.continue-on-error");
        }

        if (format == "application/json")
        {
            var requests = new JArray();
            for (int index = 0; index < operations.Length; index++)
            {
                var operation = operations[index];
                var item = new JObject { ["id"] = (index + 1).ToString(), ["method"] = operation.Method, ["url"] = operation.Url, ["headers"] = new JObject { ["Content-Type"] = "application/json", ["Accept"] = "application/json" } };
                if (operation.Body != null)
                {
                    item["atomicityGroup"] = $"group{index}";
                    item["body"] = operation.Body;
                }

                requests.Add(item);
            }

            request.Content = new StringContent(new JObject { ["requests"] = requests }.ToString(), Encoding.UTF8, format);
        }
        else
        {
            var batch = new MultipartContent("mixed", "batch_delta_keys");
            for (int index = 0; index < operations.Length; index++)
            {
                var operation = operations[index];
                var part = new StringContent($"{operation.Method} http://localhost/odata/{operation.Url} HTTP/1.1\r\nAccept: application/json\r\nContent-Type: application/json\r\n\r\n{operation.Body?.ToString(Formatting.None)}", Encoding.UTF8);
                part.Headers.ContentType = new MediaTypeHeaderValue("application/http");
                part.Headers.Add("Content-Transfer-Encoding", "binary");
                part.Headers.Add("Content-ID", (index + 1).ToString());
                if (operation.Method == "GET")
                {
                    batch.Add(part);
                }
                else
                {
                    var changeset = new MultipartContent("mixed", $"changeset_delta_keys_{index}");
                    changeset.Add(part);
                    batch.Add(changeset);
                }
            }

            request.Content = batch;
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var responses = new List<(int Status, JObject Body)>();
        if (format == "application/json")
        {
            var batchResponse = JObject.Parse(await response.Content.ReadAsStringAsync());
            foreach (var operation in Assert.IsType<JArray>(batchResponse["responses"]))
            {
                Assert.True(responses.Count < operations.Length, "The batch returned an unexpected extra subresponse.");
                var expected = operations[responses.Count];
                Assert.True((int)operation["status"] == expected.Status, $"{expected.Method} {expected.Url}: expected {expected.Status}, received {operation["status"]}.");
                responses.Add(((int)operation["status"], Assert.IsType<JObject>(operation["body"])));
            }
        }
        else
        {
            IODataResponseMessage responseMessage = new ODataMessageWrapper(await response.Content.ReadAsStreamAsync(), response.Content.Headers);
            using var messageReader = new ODataMessageReader(responseMessage, new ODataMessageReaderSettings());
            var batchReader = messageReader.CreateODataBatchReader();
            while (batchReader.Read())
            {
                if (batchReader.State == ODataBatchReaderState.Operation)
                {
                    var operation = batchReader.CreateOperationResponseMessage();
                    Assert.True(responses.Count < operations.Length, "The batch returned an unexpected extra subresponse.");
                    var expected = operations[responses.Count];
                    Assert.True(operation.StatusCode == expected.Status, $"{expected.Method} {expected.Url}: expected {expected.Status}, received {operation.StatusCode}.");
                    using var bodyReader = new StreamReader(operation.GetStream());
                    responses.Add((operation.StatusCode, JObject.Parse(await bodyReader.ReadToEndAsync())));
                }
            }
        }

        Assert.Equal(continueOnError ? operations.Length : 3, responses.Count);
        for (int index = 0; index < responses.Count; index++)
        {
            if (operations[index].Expected == null)
            {
                Assert.NotNull(responses[index].Body["error"]);
                Assert.NotEmpty((string)responses[index].Body["error"]["message"]);
            }
            else
            {
                foreach (var property in operations[index].Expected.Properties())
                {
                    Assert.True(JToken.DeepEquals(property.Value, responses[index].Body[property.Name]), $"Operation {index + 1} ({operations[index].Method} {operations[index].Url}): {responses[index].Body}");
                }
            }
        }

        using var storedResponse = await client.GetAsync("odata/DeltaKeyDetachedCustomers");
        Assert.Equal(HttpStatusCode.OK, storedResponse.StatusCode);
        var customers = (JArray)JObject.Parse(await storedResponse.Content.ReadAsStringAsync())["value"];
        Assert.Equal(continueOnError ? 4 : 3, customers.Count);
        var storedOriginal = Assert.Single(customers.Where(customer => (int)customer["Id"] == 1));
        Assert.Equal("Original", (string)storedOriginal["Name"]);
        Assert.Equal(10, (int)storedOriginal["Price"]);
        var storedOther = Assert.Single(customers.Where(customer => (int)customer["Id"] == 2));
        Assert.Equal(continueOnError ? "Patched after error" : "Other", (string)storedOther["Name"]);
        Assert.Equal(continueOnError ? 25 : 20, (int)storedOther["Price"]);
        var storedBeforeError = Assert.Single(customers.Where(customer => (int)customer["Id"] == 4));
        Assert.Equal("Created before error", (string)storedBeforeError["Name"]);
        Assert.Equal(40, (int)storedBeforeError["Price"]);
        if (continueOnError)
        {
            var storedCreated = Assert.Single(customers.Where(customer => (int)customer["Id"] == 3));
            Assert.Equal("Created after error", (string)storedCreated["Name"]);
            Assert.Equal(30, (int)storedCreated["Price"]);
        }
    }
}
