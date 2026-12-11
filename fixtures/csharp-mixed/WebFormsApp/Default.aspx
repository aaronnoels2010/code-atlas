<%@ Page Title="Home" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="Default.aspx.cs" Inherits="WebFormsApp._Default" %>
<asp:Content ID="Body" ContentPlaceHolderID="MainContent" runat="server">
  <asp:TextBox ID="InputBox" runat="server" />
  <asp:Button ID="SubmitButton" runat="server" Text="Add" OnClick="SubmitButton_Click" />
  <asp:Label ID="ResultLabel" runat="server" />
</asp:Content>
